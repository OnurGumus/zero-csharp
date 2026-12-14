// The XML DOM: .NET's System.Xml XmlDocument and the XmlNode family, so code
// written against it compiles here and on .NET alike.
//
//   XmlDocument doc = new XmlDocument();
//   doc.LoadXml(text);
//   foreach (XmlElement book in doc.DocumentElement.GetElementsByTagName("book"))
//       Console.WriteLine(book.GetAttribute("id") + " " + book["title"].InnerText);
//   XmlElement added = doc.CreateElement("book");
//   added.SetAttribute("id", "3");
//   doc.DocumentElement.AppendChild(added);
//   string saved = doc.OuterXml;
//
// Ported from .NET's System.Private.Xml/src/System/Xml/Dom (MIT;
// lib/THIRD-PARTY-NOTICES.txt): the node classes, the attribute and node
// collections, the name table of XmlNames, XmlLoader (which builds a tree
// from an XmlReader) and XmlDOMTextWriter. As in .NET, Load and LoadXml read
// with the V1 XmlTextReader's settings (lib/XmlReaderImpl.cs has them: no
// line-end normalization, entity references reported), and OuterXml and
// Save write with the V1 XmlTextWriter. scripts/xml-check compares it with
// .NET 11 over random documents, random trees built by API and random
// changes: the text of every node, names, counts, the Save output, and each
// exception's type and message.
//
// What differs from .NET:
// - No DTDs: a document with a DOCTYPE doesn't load (NotSupportedException,
//   as lib/'s XmlReader with DtdProcessing.Parse); CreateDocumentType makes
//   the node without parsing its internal subset, so DocumentType.Entities
//   and Notations stay empty, no default attributes are added, no ID
//   attributes are known (GetElementById returns null) and entity references
//   other than the five predefined ones expand to nothing.
// - No XPath (SelectNodes, SelectSingleNode, CreateNavigator), no schema
//   validation (Schemas, Validate, SchemaInfo), no XmlNodeReader, no
//   XmlResolver, no Load or Save with a file name, no async.
// - No NodeInserting/NodeInserted/NodeRemoving/NodeRemoved/NodeChanging/
//   NodeChanged events (zerocore's delegates don't combine). The lists
//   GetElementsByTagName returns still follow changes as .NET's do (.NET
//   keeps them up to date with those events); they stay registered with
//   their document until disposed (.NET lets the garbage collector drop
//   them), so dispose those made in a loop.
// - XmlNode doesn't implement ICloneable or IXPathNavigable (zerocore has no
//   ICloneable); Clone() is there.
// - When Load, LoadXml or an InnerXml setter throws inside lib's Catch.Run,
//   the document is left as .NET leaves it (.NET's finally blocks are
//   replaced by a Catch.Run that rethrows).

#nullable enable
// Kept from .NET so the two compare line by line: nullability the original
// doesn't spell out either.
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8618, CS8625
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Text;

namespace System.Xml
{
    // From XmlNode.cs
    // Represents a single node in the document.
    public abstract class XmlNode : IEnumerable
    {
        internal XmlNode? parentNode; //this pointer is reused to save the userdata information, need to prevent internal user access the pointer directly.

        internal XmlNode()
        {
        }

        internal XmlNode(XmlDocument doc)
        {
            if (doc == null)
                throw new ArgumentException(DomSR.Xdom_Node_Null_Doc);
            this.parentNode = doc;
        }

        // Gets the name of the node.
        public abstract string Name
        {
            get;
        }

        // Gets or sets the value of the node.
        public virtual string? Value
        {
            get { return null; }
            set { throw new InvalidOperationException(SR.Format(DomSR.Xdom_Node_SetVal, XmlReader.NodeTypeName(NodeType))); }
        }

        // Gets the type of the current node.
        public abstract XmlNodeType NodeType
        {
            get;
        }

        // Gets the parent of this node (for nodes that can have parents).
        public virtual XmlNode? ParentNode
        {
            get
            {
                Debug.Assert(parentNode != null);

                if (parentNode.NodeType != XmlNodeType.Document)
                {
                    return parentNode;
                }

                // Linear lookup through the children of the document
                XmlLinkedNode? firstChild = parentNode.FirstChild as XmlLinkedNode;
                if (firstChild != null)
                {
                    XmlLinkedNode? node = firstChild;
                    do
                    {
                        if (node == this)
                        {
                            return parentNode;
                        }
                        node = node.next;
                    }
                    while (node != null
                           && node != firstChild);
                }
                return null;
            }
        }

        // Gets all children of this node.
        public virtual XmlNodeList ChildNodes
        {
            get { return new XmlChildNodes(this); }
        }

        // Gets the node immediately preceding this node.
        public virtual XmlNode? PreviousSibling
        {
            get { return null; }
        }

        // Gets the node immediately following this node.
        public virtual XmlNode? NextSibling
        {
            get { return null; }
        }

        // Gets a XmlAttributeCollection containing the attributes
        // of this node.
        public virtual XmlAttributeCollection? Attributes
        {
            get { return null; }
        }

        // Gets the XmlDocument that contains this node.
        public virtual XmlDocument? OwnerDocument
        {
            get
            {
                Debug.Assert(parentNode != null);
                if (parentNode.NodeType == XmlNodeType.Document)
                    return (XmlDocument)parentNode;
                return parentNode.OwnerDocument;
            }
        }

        // Gets the first child of this node.
        public virtual XmlNode? FirstChild
        {
            get
            {
                XmlLinkedNode? linkedNode = LastNode;
                if (linkedNode != null)
                    return linkedNode.next;

                return null;
            }
        }

        // Gets the last child of this node.
        public virtual XmlNode? LastChild
        {
            get { return LastNode; }
        }

        internal virtual bool IsContainer
        {
            get { return false; }
        }

        internal virtual XmlLinkedNode? LastNode
        {
            get { return null; }
            set { }
        }

        internal bool AncestorNode(XmlNode node)
        {
            XmlNode? n = this.ParentNode;

            while (n != null && n != this)
            {
                if (n == node)
                    return true;
                n = n.ParentNode;
            }

            return false;
        }

        //trace to the top to find out its parent node.
        internal bool IsConnected()
        {
            XmlNode? parent = ParentNode;
            while (parent != null && !(parent.NodeType == XmlNodeType.Document))
                parent = parent.ParentNode;
            return parent != null;
        }

        // Inserts the specified node immediately before the specified reference node.
        public virtual XmlNode? InsertBefore(XmlNode newChild, XmlNode? refChild)
        {
            if (this == newChild || AncestorNode(newChild))
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Child);

            if (refChild == null)
                return AppendChild(newChild);

            if (!IsContainer)
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Contain);

            if (refChild.ParentNode != this)
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Path);

            if (newChild == refChild)
                return newChild;

            XmlDocument? childDoc = newChild.OwnerDocument;
            XmlDocument? thisDoc = OwnerDocument;
            if (childDoc != null && childDoc != thisDoc && childDoc != this)
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Context);

            if (!CanInsertBefore(newChild, refChild))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Location);

            newChild.ParentNode?.RemoveChild(newChild);

            // special case for doc-fragment.
            if (newChild.NodeType == XmlNodeType.DocumentFragment)
            {
                XmlNode? first = newChild.FirstChild;
                XmlNode? node = first;
                if (node != null)
                {
                    newChild.RemoveChild(node);
                    InsertBefore(node, refChild);
                    // insert the rest of the children after this one.
                    InsertAfter(newChild, node);
                }
                return first;
            }

            if (!(newChild is XmlLinkedNode) || !IsValidChildType(newChild.NodeType))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_TypeConflict);

            XmlLinkedNode newNode = (XmlLinkedNode)newChild;
            XmlLinkedNode refNode = (XmlLinkedNode)refChild;

            bool notify = BeforeChange(newChild, newChild.ParentNode, this);

            if (refNode == FirstChild)
            {
                newNode.next = refNode;
                LastNode!.next = newNode;
                newNode.SetParent(this);

                if (newNode.IsText)
                {
                    if (refNode.IsText)
                    {
                        NestTextNodes(newNode, refNode);
                    }
                }
            }
            else
            {
                XmlLinkedNode prevNode = (XmlLinkedNode)refNode.PreviousSibling!;

                newNode.next = refNode;
                prevNode.next = newNode;
                newNode.SetParent(this);

                if (prevNode.IsText)
                {
                    if (newNode.IsText)
                    {
                        NestTextNodes(prevNode, newNode);
                        if (refNode.IsText)
                        {
                            NestTextNodes(newNode, refNode);
                        }
                    }
                    else
                    {
                        if (refNode.IsText)
                        {
                            UnnestTextNodes(prevNode, refNode);
                        }
                    }
                }
                else
                {
                    if (newNode.IsText)
                    {
                        if (refNode.IsText)
                        {
                            NestTextNodes(newNode, refNode);
                        }
                    }
                }
            }

            if (notify)
                AfterChange(newNode, true);

            return newNode;
        }

        // Inserts the specified node immediately after the specified reference node.
        public virtual XmlNode? InsertAfter(XmlNode newChild, XmlNode? refChild)
        {
            if (this == newChild || AncestorNode(newChild))
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Child);

            if (refChild == null)
                return PrependChild(newChild);

            if (!IsContainer)
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Contain);

            if (refChild.ParentNode != this)
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Path);

            if (newChild == refChild)
                return newChild;

            XmlDocument? childDoc = newChild.OwnerDocument;
            XmlDocument? thisDoc = OwnerDocument;
            if (childDoc != null && childDoc != thisDoc && childDoc != this)
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Context);

            if (!CanInsertAfter(newChild, refChild))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Location);

            newChild.ParentNode?.RemoveChild(newChild);

            // special case for doc-fragment.
            if (newChild.NodeType == XmlNodeType.DocumentFragment)
            {
                XmlNode last = refChild;
                XmlNode? first = newChild.FirstChild;
                XmlNode? node = first;
                while (node != null)
                {
                    XmlNode? next = node.NextSibling;
                    newChild.RemoveChild(node);
                    InsertAfter(node, last);
                    last = node;
                    node = next;
                }
                return first;
            }

            if (!(newChild is XmlLinkedNode) || !IsValidChildType(newChild.NodeType))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_TypeConflict);

            XmlLinkedNode newNode = (XmlLinkedNode)newChild;
            XmlLinkedNode refNode = (XmlLinkedNode)refChild;

            bool notify = BeforeChange(newChild, newChild.ParentNode, this);

            if (refNode == LastNode)
            {
                newNode.next = refNode.next;
                refNode.next = newNode;
                LastNode = newNode;
                newNode.SetParent(this);

                if (refNode.IsText)
                {
                    if (newNode.IsText)
                    {
                        NestTextNodes(refNode, newNode);
                    }
                }
            }
            else
            {
                XmlLinkedNode nextNode = refNode.next!;

                newNode.next = nextNode;
                refNode.next = newNode;
                newNode.SetParent(this);

                if (refNode.IsText)
                {
                    if (newNode.IsText)
                    {
                        NestTextNodes(refNode, newNode);
                        if (nextNode.IsText)
                        {
                            NestTextNodes(newNode, nextNode);
                        }
                    }
                    else
                    {
                        if (nextNode.IsText)
                        {
                            UnnestTextNodes(refNode, nextNode);
                        }
                    }
                }
                else
                {
                    if (newNode.IsText)
                    {
                        if (nextNode.IsText)
                        {
                            NestTextNodes(newNode, nextNode);
                        }
                    }
                }
            }

            if (notify)
                AfterChange(newNode, true);

            return newNode;
        }

        // Replaces the child node oldChild with newChild node.
        public virtual XmlNode ReplaceChild(XmlNode newChild, XmlNode oldChild)
        {
            XmlNode? nextNode = oldChild.NextSibling;
            RemoveChild(oldChild);
            InsertBefore(newChild, nextNode);
            return oldChild;
        }

        // Removes specified child node.
        public virtual XmlNode RemoveChild(XmlNode oldChild)
        {
            if (!IsContainer)
                throw new InvalidOperationException(DomSR.Xdom_Node_Remove_Contain);

            if (oldChild.ParentNode != this)
                throw new ArgumentException(DomSR.Xdom_Node_Remove_Child);

            XmlLinkedNode oldNode = (XmlLinkedNode)oldChild;

            bool notify = BeforeChange(oldNode, this, null);

            XmlLinkedNode? lastNode = LastNode;

            if (oldNode == FirstChild)
            {
                if (oldNode == lastNode)
                {
                    LastNode = null;
                    oldNode.next = null;
                    oldNode.SetParent(null);
                }
                else
                {
                    XmlLinkedNode nextNode = oldNode.next!;

                    if (nextNode.IsText)
                    {
                        if (oldNode.IsText)
                        {
                            UnnestTextNodes(oldNode, nextNode);
                        }
                    }

                    lastNode!.next = nextNode;
                    oldNode.next = null;
                    oldNode.SetParent(null);
                }
            }
            else
            {
                if (oldNode == lastNode)
                {
                    XmlLinkedNode prevNode = (XmlLinkedNode)oldNode.PreviousSibling!;
                    prevNode.next = oldNode.next;
                    LastNode = prevNode;
                    oldNode.next = null;
                    oldNode.SetParent(null);
                }
                else
                {
                    XmlLinkedNode prevNode = (XmlLinkedNode)oldNode.PreviousSibling!;
                    XmlLinkedNode nextNode = oldNode.next!;

                    if (nextNode.IsText)
                    {
                        if (prevNode.IsText)
                        {
                            NestTextNodes(prevNode, nextNode);
                        }
                        else
                        {
                            if (oldNode.IsText)
                            {
                                UnnestTextNodes(oldNode, nextNode);
                            }
                        }
                    }

                    prevNode.next = nextNode;
                    oldNode.next = null;
                    oldNode.SetParent(null);
                }
            }

            if (notify)
                AfterChange(oldNode, false);

            return oldChild;
        }

        // Adds the specified node to the beginning of the list of children of this node.
        public virtual XmlNode? PrependChild(XmlNode newChild)
        {
            return InsertBefore(newChild, FirstChild);
        }

        // Adds the specified node to the end of the list of children of this node.
        public virtual XmlNode? AppendChild(XmlNode newChild)
        {
            XmlDocument? thisDoc = OwnerDocument ?? this as XmlDocument;

            if (!IsContainer)
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Contain);

            if (this == newChild || AncestorNode(newChild))
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Child);

            newChild.ParentNode?.RemoveChild(newChild);

            XmlDocument? childDoc = newChild.OwnerDocument;
            if (childDoc != null && childDoc != thisDoc && childDoc != this)
                throw new ArgumentException(DomSR.Xdom_Node_Insert_Context);

            // special case for doc-fragment.
            if (newChild.NodeType == XmlNodeType.DocumentFragment)
            {
                XmlNode? first = newChild.FirstChild;
                XmlNode? node = first;
                while (node != null)
                {
                    XmlNode? next = node.NextSibling;
                    newChild.RemoveChild(node);
                    AppendChild(node);
                    node = next;
                }
                return first;
            }

            if (!(newChild is XmlLinkedNode) || !IsValidChildType(newChild.NodeType))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_TypeConflict);

            if (!CanInsertAfter(newChild, LastChild))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Location);

            bool notify = BeforeChange(newChild, newChild.ParentNode, this);

            XmlLinkedNode? refNode = LastNode;
            XmlLinkedNode newNode = (XmlLinkedNode)newChild;

            if (refNode == null)
            {
                newNode.next = newNode;
                LastNode = newNode;
                newNode.SetParent(this);
            }
            else
            {
                newNode.next = refNode.next;
                refNode.next = newNode;
                LastNode = newNode;
                newNode.SetParent(this);

                if (refNode.IsText)
                {
                    if (newNode.IsText)
                    {
                        NestTextNodes(refNode, newNode);
                    }
                }
            }

            if (notify)
                AfterChange(newNode, true);

            return newNode;
        }

        //the function is provided only at Load time to speed up Load process
        internal virtual XmlNode AppendChildForLoad(XmlNode newChild, XmlDocument doc)
        {
            XmlLinkedNode? refNode = LastNode;
            XmlLinkedNode newNode = (XmlLinkedNode)newChild;

            if (refNode == null)
            {
                newNode.next = newNode;
                LastNode = newNode;
                newNode.SetParentForLoad(this);
            }
            else
            {
                newNode.next = refNode.next;
                refNode.next = newNode;
                LastNode = newNode;
                if (refNode.IsText
                    && newNode.IsText)
                {
                    NestTextNodes(refNode, newNode);
                }
                else
                {
                    newNode.SetParentForLoad(this);
                }
            }

            doc.AfterChangeForLoad(newNode);

            return newNode;
        }

        internal virtual bool IsValidChildType(XmlNodeType type)
        {
            return false;
        }

        internal virtual bool CanInsertBefore(XmlNode newChild, XmlNode? refChild)
        {
            return true;
        }

        internal virtual bool CanInsertAfter(XmlNode newChild, XmlNode? refChild)
        {
            return true;
        }

        // Gets a value indicating whether this node has any child nodes.
        public virtual bool HasChildNodes
        {
            get { return LastNode != null; }
        }

        // Creates a duplicate of this node.
        public abstract XmlNode CloneNode(bool deep);

        internal virtual void CopyChildren(XmlDocument doc, XmlNode container, bool deep)
        {
            for (XmlNode? child = container.FirstChild; child != null; child = child.NextSibling)
            {
                AppendChildForLoad(child.CloneNode(deep), doc);
            }
        }

        // DOM Level 2

        // Puts all XmlText nodes in the full depth of the sub-tree
        // underneath this XmlNode into a "normal" form where only
        // markup (e.g., tags, comments, processing instructions, CDATA sections,
        // and entity references) separates XmlText nodes, that is, there
        // are no adjacent XmlText nodes.
        public virtual void Normalize()
        {
            XmlNode? firstChildTextLikeNode = null;
            StringBuilder sb = new StringBuilder();
            for (XmlNode? crtChild = this.FirstChild; crtChild != null;)
            {
                XmlNode? nextChild = crtChild.NextSibling;
                switch (crtChild.NodeType)
                {
                    case XmlNodeType.Text:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        {
                            sb.Append(crtChild.Value);
                            XmlNode? winner = NormalizeWinner(firstChildTextLikeNode, crtChild);
                            if (winner == firstChildTextLikeNode)
                            {
                                this.RemoveChild(crtChild);
                            }
                            else
                            {
                                if (firstChildTextLikeNode != null)
                                    this.RemoveChild(firstChildTextLikeNode);
                                firstChildTextLikeNode = crtChild;
                            }
                            break;
                        }
                    case XmlNodeType.Element:
                        {
                            crtChild.Normalize();
                            goto default;
                        }
                    default:
                        {
                            if (firstChildTextLikeNode != null)
                            {
                                firstChildTextLikeNode.Value = sb.ToString();
                                firstChildTextLikeNode = null;
                            }
                            sb.Clear();
                            break;
                        }
                }
                crtChild = nextChild;
            }
            if (firstChildTextLikeNode != null && sb.Length > 0)
                firstChildTextLikeNode.Value = sb.ToString();
        }

        private static XmlNode? NormalizeWinner(XmlNode? firstNode, XmlNode secondNode)
        {
            //first node has the priority
            if (firstNode == null)
                return secondNode;
            if (firstNode.NodeType == XmlNodeType.Text)
                return firstNode;
            if (secondNode.NodeType == XmlNodeType.Text)
                return secondNode;
            if (firstNode.NodeType == XmlNodeType.SignificantWhitespace)
                return firstNode;
            if (secondNode.NodeType == XmlNodeType.SignificantWhitespace)
                return secondNode;
            if (firstNode.NodeType == XmlNodeType.Whitespace)
                return firstNode;
            if (secondNode.NodeType == XmlNodeType.Whitespace)
                return secondNode;
            return null;
        }

        // Test if the DOM implementation implements a specific feature.
        public virtual bool Supports(string feature, string version)
        {
            if (string.Equals("XML", feature, StringComparison.OrdinalIgnoreCase))
            {
                if (version == null || version == "1.0" || version == "2.0")
                    return true;
            }
            return false;
        }

        // Gets the namespace URI of this node.
        public virtual string NamespaceURI
        {
            get { return ""; }
        }

        // Gets or sets the namespace prefix of this node.
        public virtual string Prefix
        {
            get { return ""; }
            set { }
        }

        // Gets the name of the node without the namespace prefix.
        public abstract string LocalName
        {
            get;
        }

        // Microsoft extensions

        // Gets a value indicating whether the node is read-only.
        public virtual bool IsReadOnly
        {
            get
            {
                return HasReadOnlyParent(this);
            }
        }

        internal static bool HasReadOnlyParent(XmlNode? n)
        {
            while (n != null)
            {
                switch (n.NodeType)
                {
                    case XmlNodeType.EntityReference:
                    case XmlNodeType.Entity:
                        return true;

                    case XmlNodeType.Attribute:
                        n = ((XmlAttribute)n).OwnerElement;
                        break;

                    default:
                        n = n.ParentNode;
                        break;
                }
            }
            return false;
        }

        // Creates a duplicate of this node.
        public virtual XmlNode Clone()
        {
            return this.CloneNode(true);
        }

        // Provides a simple ForEach-style iteration over the
        // collection of nodes in this XmlNamedNodeMap.
        IEnumerator IEnumerable.GetEnumerator()
        {
            return new XmlChildEnumerator(this);
        }

        public IEnumerator GetEnumerator()
        {
            return new XmlChildEnumerator(this);
        }

        private void AppendChildText(StringBuilder builder)
        {
            for (XmlNode? child = FirstChild; child != null; child = child.NextSibling)
            {
                if (child.FirstChild == null)
                {
                    if (child.NodeType == XmlNodeType.Text || child.NodeType == XmlNodeType.CDATA
                        || child.NodeType == XmlNodeType.Whitespace || child.NodeType == XmlNodeType.SignificantWhitespace)
                        builder.Append(child.InnerText);
                }
                else
                {
                    child.AppendChildText(builder);
                }
            }
        }

        // Gets or sets the concatenated values of the node and
        // all its children.
        public virtual string InnerText
        {
            get
            {
                XmlNode? fc = FirstChild;
                if (fc == null)
                {
                    return "";
                }
                if (fc.NextSibling == null)
                {
                    XmlNodeType nodeType = fc.NodeType;
                    switch (nodeType)
                    {
                        case XmlNodeType.Text:
                        case XmlNodeType.CDATA:
                        case XmlNodeType.Whitespace:
                        case XmlNodeType.SignificantWhitespace:
                            return fc.Value!;
                    }
                }

                StringBuilder builder = new StringBuilder();
                AppendChildText(builder);
                return builder.ToString();
            }

            set
            {
                XmlNode? firstChild = FirstChild;
                if (firstChild != null  //there is one child
                    && firstChild.NextSibling == null // and exactly one
                    && firstChild.NodeType == XmlNodeType.Text)//which is a text node
                {
                    //this branch is for perf reason and event fired when TextNode.Value is changed
                    firstChild.Value = value;
                }
                else
                {
                    RemoveAll();
                    AppendChild(OwnerDocument!.CreateTextNode(value));
                }
            }
        }

        // Gets the markup representing this node and all its children.
        public virtual string OuterXml
        {
            get
            {
                StringWriter sw = new StringWriter(CultureInfo.InvariantCulture);
                XmlDOMTextWriter xw = new XmlDOMTextWriter(sw);
                WriteTo(xw);
                xw.Close();
                return sw.ToString();
            }
        }

        // Gets or sets the markup representing just the children of this node.
        public virtual string InnerXml
        {
            get
            {
                StringWriter sw = new StringWriter(CultureInfo.InvariantCulture);
                XmlDOMTextWriter xw = new XmlDOMTextWriter(sw);
                WriteContentTo(xw);
                xw.Close();
                return sw.ToString();
            }

            set
            {
                throw new InvalidOperationException(DomSR.Xdom_Set_InnerXml);
            }
        }

        public virtual string BaseURI
        {
            get
            {
                XmlNode? curNode = this.ParentNode; //save one while loop since if going to here, the nodetype of this node can't be document, entity and entityref
                while (curNode != null)
                {
                    XmlNodeType nt = curNode.NodeType;
                    //EntityReference's children come from the dtd where they are defined.
                    //we need to investigate the same thing for entity's children if they are defined in an external dtd file.
                    if (nt == XmlNodeType.EntityReference)
                        return ""; // .NET's ChildBaseURI: the entity's, and there are none (no DTD)
                    if (nt == XmlNodeType.Document
                        || nt == XmlNodeType.Entity
                        || nt == XmlNodeType.Attribute)
                        return curNode.BaseURI;
                    curNode = curNode.ParentNode;
                }
                return "";
            }
        }

        // Saves the current node to the specified XmlWriter.
        public abstract void WriteTo(XmlWriter w);

        // Saves all the children of the node to the specified XmlWriter.
        public abstract void WriteContentTo(XmlWriter w);

        // Removes all the children and/or attributes
        // of the current node.
        public virtual void RemoveAll()
        {
            XmlNode? child = FirstChild;
            XmlNode? sibling;

            while (child != null)
            {
                sibling = child.NextSibling;
                RemoveChild(child);
                child = sibling;
            }
        }

        internal XmlDocument Document
        {
            get
            {
                if (NodeType == XmlNodeType.Document)
                    return (XmlDocument)this;
                return OwnerDocument!;
            }
        }

        // Looks up the closest xmlns declaration for the given
        // prefix that is in scope for the current node and returns
        // the namespace URI in the declaration.
        public virtual string GetNamespaceOfPrefix(string prefix)
        {
            string? namespaceName = GetNamespaceOfPrefixStrict(prefix);
            return namespaceName ?? "";
        }

        internal string? GetNamespaceOfPrefixStrict(string prefix)
        {
            XmlDocument doc = Document;
            string? pref = prefix;
            if (doc != null)
            {
                pref = doc.NameTable.Get(pref);
                if (pref == null)
                    return null;

                XmlNode? node = this;
                while (node != null)
                {
                    if (node.NodeType == XmlNodeType.Element)
                    {
                        XmlElement elem = (XmlElement)node;
                        if (elem.HasAttributes)
                        {
                            XmlAttributeCollection attrs = elem.Attributes;
                            if (pref.Length == 0)
                            {
                                for (int iAttr = 0; iAttr < attrs.Count; iAttr++)
                                {
                                    XmlAttribute attr = attrs[iAttr];
                                    if (attr.Prefix.Length == 0)
                                    {
                                        if (Ref.Equal(attr.LocalName, doc.strXmlns))
                                        {
                                            return attr.Value; // found xmlns
                                        }
                                    }
                                }
                            }
                            else
                            {
                                for (int iAttr = 0; iAttr < attrs.Count; iAttr++)
                                {
                                    XmlAttribute attr = attrs[iAttr];
                                    if (Ref.Equal(attr.Prefix, doc.strXmlns))
                                    {
                                        if (Ref.Equal(attr.LocalName, pref))
                                        {
                                            return attr.Value; // found xmlns:prefix
                                        }
                                    }
                                    else if (Ref.Equal(attr.Prefix, pref))
                                    {
                                        return attr.NamespaceURI; // found prefix:attr
                                    }
                                }
                            }
                        }
                        if (Ref.Equal(node.Prefix, pref))
                        {
                            return node.NamespaceURI;
                        }
                        node = node.ParentNode;
                    }
                    else if (node.NodeType == XmlNodeType.Attribute)
                    {
                        node = ((XmlAttribute)node).OwnerElement;
                    }
                    else
                    {
                        node = node.ParentNode;
                    }
                }
                if (Ref.Equal(doc.strXml, pref))
                { // xmlns:xml
                    return doc.strReservedXml;
                }
                else if (Ref.Equal(doc.strXmlns, pref))
                { // xmlns:xmlns
                    return doc.strReservedXmlns;
                }
            }
            return null;
        }

        // Looks up the closest xmlns declaration for the given namespace
        // URI that is in scope for the current node and returns
        // the prefix defined in that declaration.
        public virtual string GetPrefixOfNamespace(string namespaceURI)
        {
            return GetPrefixOfNamespaceStrict(namespaceURI) ?? "";
        }

        internal string? GetPrefixOfNamespaceStrict(string namespaceURI)
        {
            XmlDocument doc = Document;
            if (doc != null)
            {
                namespaceURI = doc.NameTable.Add(namespaceURI);

                XmlNode? node = this;
                while (node != null)
                {
                    if (node.NodeType == XmlNodeType.Element)
                    {
                        XmlElement elem = (XmlElement)node;
                        if (elem.HasAttributes)
                        {
                            XmlAttributeCollection attrs = elem.Attributes;
                            for (int iAttr = 0; iAttr < attrs.Count; iAttr++)
                            {
                                XmlAttribute attr = attrs[iAttr];
                                if (attr.Prefix.Length == 0)
                                {
                                    if (Ref.Equal(attr.LocalName, doc.strXmlns))
                                    {
                                        if (attr.Value == namespaceURI)
                                        {
                                            return ""; // found xmlns="namespaceURI"
                                        }
                                    }
                                }
                                else if (Ref.Equal(attr.Prefix, doc.strXmlns))
                                {
                                    if (attr.Value == namespaceURI)
                                    {
                                        return attr.LocalName; // found xmlns:prefix="namespaceURI"
                                    }
                                }
                                else if (Ref.Equal(attr.NamespaceURI, namespaceURI))
                                {
                                    return attr.Prefix; // found prefix:attr
                                }
                            }
                        }
                        if (Ref.Equal(node.NamespaceURI, namespaceURI))
                        {
                            return node.Prefix;
                        }
                        node = node.ParentNode;
                    }
                    else if (node.NodeType == XmlNodeType.Attribute)
                    {
                        node = ((XmlAttribute)node).OwnerElement;
                    }
                    else
                    {
                        node = node.ParentNode;
                    }
                }
                if (Ref.Equal(doc.strReservedXml, namespaceURI))
                { // xmlns:xml
                    return doc.strXml;
                }
                else if (Ref.Equal(doc.strReservedXmlns, namespaceURI))
                { // xmlns:xmlns
                    return doc.strXmlns;
                }
            }
            return null;
        }

        // Retrieves the first child element with the specified name.
        public virtual XmlElement? this[string name]
        {
            get
            {
                for (XmlNode? n = FirstChild; n != null; n = n.NextSibling)
                {
                    if (n.NodeType == XmlNodeType.Element && n.Name == name)
                        return (XmlElement)n;
                }
                return null;
            }
        }

        // Retrieves the first child element with the specified LocalName and
        // NamespaceURI.
        public virtual XmlElement? this[string localname, string ns]
        {
            get
            {
                for (XmlNode? n = FirstChild; n != null; n = n.NextSibling)
                {
                    if (n.NodeType == XmlNodeType.Element && n.LocalName == localname && n.NamespaceURI == ns)
                        return (XmlElement)n;
                }
                return null;
            }
        }

        internal virtual void SetParent(XmlNode? node)
        {
            if (node == null)
            {
                this.parentNode = OwnerDocument;
            }
            else
            {
                this.parentNode = node;
            }
        }

        internal virtual void SetParentForLoad(XmlNode node)
        {
            this.parentNode = node;
        }

        internal static void SplitName(string name, out string prefix, out string localName)
        {
            int colonPos = name.IndexOf(':'); // ordinal compare
            if (-1 == colonPos || 0 == colonPos || name.Length - 1 == colonPos)
            {
                prefix = "";
                localName = name;
            }
            else
            {
                prefix = name.Substring(0, colonPos);
                localName = name.Substring(colonPos + 1);
            }
        }

        internal virtual XmlNode? FindChild(XmlNodeType type)
        {
            for (XmlNode? child = FirstChild; child != null; child = child.NextSibling)
            {
                if (child.NodeType == type)
                {
                    return child;
                }
            }
            return null;
        }

        // .NET's GetEventArgs, without the events (see the header): the
        // read-only check, and whether the document's element lists want to
        // hear of the change (.NET makes event arguments only then).
        internal virtual bool BeforeChange(XmlNode node, XmlNode? oldParent, XmlNode? newParent)
        {
            XmlDocument? doc = OwnerDocument;
            if (doc != null)
            {
                if (!doc.IsLoading)
                {
                    if (((newParent != null && newParent.IsReadOnly) || (oldParent != null && oldParent.IsReadOnly)))
                        throw new InvalidOperationException(DomSR.Xdom_Node_Modify_ReadOnly);
                }
                return doc.BeforeChange(node, oldParent, newParent);
            }
            return false;
        }

        // .NET's AfterEvent for NodeInserted and NodeRemoved, which only the
        // element lists listen to.
        internal virtual void AfterChange(XmlNode node, bool inserted)
        {
            OwnerDocument!.AfterChange(node, inserted);
        }

        internal virtual bool IsText
        {
            get
            {
                return false;
            }
        }

        public virtual XmlNode? PreviousText
        {
            get
            {
                return null;
            }
        }

        internal static void NestTextNodes(XmlNode prevNode, XmlNode nextNode)
        {
            Debug.Assert(prevNode.IsText);
            Debug.Assert(nextNode.IsText);

            nextNode.parentNode = prevNode;
        }

        internal static void UnnestTextNodes(XmlNode prevNode, XmlNode nextNode)
        {
            Debug.Assert(prevNode.IsText);
            Debug.Assert(nextNode.IsText);

            nextNode.parentNode = prevNode.ParentNode;
        }
    }

    // From XmlLinkedNode.cs
    // Gets the node immediately preceding or following this node.
    public abstract class XmlLinkedNode : XmlNode
    {
        internal XmlLinkedNode? next;

        internal XmlLinkedNode(XmlDocument doc) : base(doc)
        {
            next = null;
        }

        // Gets the node immediately preceding this node.
        public override XmlNode? PreviousSibling
        {
            get
            {
                XmlNode? parent = ParentNode;
                if (parent != null)
                {
                    XmlNode? node = parent.FirstChild;
                    while (node != null)
                    {
                        XmlNode? nextSibling = node.NextSibling;
                        if (nextSibling == this)
                        {
                            break;
                        }
                        node = nextSibling;
                    }
                    return node;
                }
                return null;
            }
        }

        // Gets the node immediately following this node.
        public override XmlNode? NextSibling
        {
            get
            {
                XmlNode? parent = ParentNode;
                if (parent != null)
                {
                    if (next != parent.FirstChild)
                        return next;
                }
                return null;
            }
        }
    }

    // From XmlCharacterData.cs
    // Provides text-manipulation methods that are used by several classes.
    public abstract class XmlCharacterData : XmlLinkedNode
    {
        private string? _data;

        //base(doc) will throw exception if doc is null.
        protected internal XmlCharacterData(string? data, XmlDocument doc) : base(doc)
        {
            _data = data;
        }

        // Gets or sets the value of the node.
        public override string? Value
        {
            get { return Data; }
            set { Data = value; }
        }

        // Gets or sets the concatenated values of the node and
        // all its children.
        public override string InnerText
        {
            get { return Value!; }
            set { Value = value; }
        }

        // Contains this node's data.
        public virtual string Data
        {
            get
            {
                if (_data != null)
                {
                    return _data;
                }
                else
                {
                    return "";
                }
            }

            set
            {
                XmlNode? parent = ParentNode;
                BeforeChange(this, parent, parent);

                _data = value;
            }
        }

        // Gets the length of the data, in characters.
        public virtual int Length
        {
            get
            {
                if (_data != null)
                {
                    return _data.Length;
                }
                return 0;
            }
        }

        // Retrieves a substring of the full string from the specified range.
        public virtual string Substring(int offset, int count)
        {
            int len = _data != null ? _data.Length : 0;
            if (len > 0)
            {
                if (len < (offset + count))
                {
                    count = len - offset;
                }
                return _data!.Substring(offset, count);
            }
            return "";
        }

        // Appends the specified string to the end of the character
        // data of the node.
        public virtual void AppendData(string? strData)
        {
            XmlNode? parent = ParentNode;
            int capacity = _data != null ? _data.Length : 0;
            if (strData != null) capacity += strData.Length;
            string newValue = new StringBuilder(capacity).Append(_data).Append(strData).ToString();
            BeforeChange(this, parent, parent);

            _data = newValue;
        }

        // Insert the specified string at the specified character offset.
        public virtual void InsertData(int offset, string? strData)
        {
            XmlNode? parent = ParentNode;
            int capacity = _data != null ? _data.Length : 0;
            if (strData != null) capacity += strData.Length;
            string newValue = new StringBuilder(capacity).Append(_data).Insert(offset, strData).ToString();
            BeforeChange(this, parent, parent);

            _data = newValue;
        }

        // Remove a range of characters from the node.
        public virtual void DeleteData(int offset, int count)
        {
            //Debug.Assert(offset >= 0 && offset <= Length);

            int len = _data != null ? _data.Length : 0;
            if (len > 0)
            {
                if (len < (offset + count))
                {
                    count = Math.Max(len - offset, 0);
                }
            }

            string newValue = new StringBuilder(_data).Remove(offset, count).ToString();
            XmlNode? parent = ParentNode;
            BeforeChange(this, parent, parent);

            _data = newValue;
        }

        // Replace the specified number of characters starting at the specified offset with the
        // specified string.
        public virtual void ReplaceData(int offset, int count, string? strData)
        {
            //Debug.Assert(offset >= 0 && offset <= Length);

            int len = _data != null ? _data.Length : 0;
            if (len > 0)
            {
                if (len < (offset + count))
                {
                    count = Math.Max(len - offset, 0);
                }
            }

            StringBuilder temp = new StringBuilder(_data).Remove(offset, count);
            string newValue = temp.Insert(offset, strData).ToString();

            XmlNode? parent = ParentNode;
            BeforeChange(this, parent, parent);

            _data = newValue;
        }

        internal static bool CheckOnData(string? data)
        {
            return XmlCharType.IsOnlyWhitespace(data);
        }
    }

    // From XmlText.cs
    // Represents the text content of an element or attribute.
    public class XmlText : XmlCharacterData
    {
        protected internal XmlText(string? strData, XmlDocument doc) : base(strData, doc)
        {
        }

        // Gets the name of the node.
        public override string Name
        {
            get
            {
                return OwnerDocument!.strTextName;
            }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get
            {
                return OwnerDocument!.strTextName;
            }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Text;
            }
        }

        public override XmlNode? ParentNode
        {
            get
            {
                switch (parentNode!.NodeType)
                {
                    case XmlNodeType.Document:
                        return null;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        XmlNode parent = parentNode.parentNode!;
                        while (parent.IsText)
                        {
                            parent = parent.parentNode!;
                        }
                        return parent;
                    default:
                        return parentNode;
                }
            }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateTextNode(Data);
        }

        public override string? Value
        {
            get
            {
                return Data;
            }

            set
            {
                Data = value;
            }
        }

        // Splits the node into two nodes at the specified offset, keeping
        // both in the tree as siblings.
        public virtual XmlText SplitText(int offset)
        {
            XmlNode? parentNode = this.ParentNode;
            int length = this.Length;
            ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, length);
            //if the text node is out of the living tree, throw exception.
            if (parentNode == null)
                throw new InvalidOperationException(DomSR.Xdom_TextNode_SplitText);

            int count = length - offset;
            string splitData = Substring(offset, count);
            DeleteData(offset, count);
            XmlText newTextNode = OwnerDocument!.CreateTextNode(splitData);
            parentNode.InsertAfter(newTextNode, this);
            return newTextNode;
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteString(Data);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }

        internal override bool IsText
        {
            get
            {
                return true;
            }
        }

        public override XmlNode? PreviousText
        {
            get
            {
                if (parentNode != null && parentNode.IsText)
                {
                    return parentNode;
                }
                return null;
            }
        }
    }

    // From XmlWhitespace.cs
    // Represents white space in element content.
    public class XmlWhitespace : XmlCharacterData
    {
        protected internal XmlWhitespace(string? strData, XmlDocument doc) : base(strData, doc)
        {
            if (!doc.IsLoading && !CheckOnData(strData))
                throw new ArgumentException(DomSR.Xdom_WS_Char);
        }

        // Gets the name of the node.
        public override string Name
        {
            get
            {
                return OwnerDocument!.strNonSignificantWhitespaceName;
            }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get
            {
                return OwnerDocument!.strNonSignificantWhitespaceName;
            }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.Whitespace;
            }
        }

        public override XmlNode? ParentNode
        {
            get
            {
                switch (parentNode!.NodeType)
                {
                    case XmlNodeType.Document:
                        return base.ParentNode;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        XmlNode parent = parentNode.parentNode!;
                        while (parent.IsText)
                        {
                            parent = parent.parentNode!;
                        }
                        return parent;
                    default:
                        return parentNode;
                }
            }
        }

        public override string? Value
        {
            get
            {
                return Data;
            }

            set
            {
                if (CheckOnData(value))
                    Data = value;
                else
                    throw new ArgumentException(DomSR.Xdom_WS_Char);
            }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateWhitespace(Data);
        }

        public override void WriteTo(XmlWriter w)
        {
            w.WriteWhitespace(Data);
        }

        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }

        internal override bool IsText
        {
            get
            {
                return true;
            }
        }

        public override XmlNode? PreviousText
        {
            get
            {
                if (parentNode != null && parentNode.IsText)
                {
                    return parentNode;
                }
                return null;
            }
        }
    }

    // From XmlSignificantWhiteSpace.cs
    // Represents the text content of an element or attribute.
    public class XmlSignificantWhitespace : XmlCharacterData
    {
        protected internal XmlSignificantWhitespace(string? strData, XmlDocument doc) : base(strData, doc)
        {
            if (!doc.IsLoading && !CheckOnData(strData))
                throw new ArgumentException(DomSR.Xdom_WS_Char);
        }

        // Gets the name of the node.
        public override string Name
        {
            get
            {
                return OwnerDocument!.strSignificantWhitespaceName;
            }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get
            {
                return OwnerDocument!.strSignificantWhitespaceName;
            }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.SignificantWhitespace;
            }
        }

        public override XmlNode? ParentNode
        {
            get
            {
                switch (parentNode!.NodeType)
                {
                    case XmlNodeType.Document:
                        return base.ParentNode;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        XmlNode parent = parentNode.parentNode!;
                        while (parent.IsText)
                        {
                            parent = parent.parentNode!;
                        }
                        return parent;
                    default:
                        return parentNode;
                }
            }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateSignificantWhitespace(Data);
        }

        public override string? Value
        {
            get
            {
                return Data;
            }

            set
            {
                if (CheckOnData(value))
                    Data = value;
                else
                    throw new ArgumentException(DomSR.Xdom_WS_Char);
            }
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteString(Data);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }

        internal override bool IsText
        {
            get
            {
                return true;
            }
        }

        public override XmlNode? PreviousText
        {
            get
            {
                if (parentNode != null && parentNode.IsText)
                {
                    return parentNode;
                }
                return null;
            }
        }
    }

    // From XmlCDataSection.cs
    // Used to quote or escape blocks of text to keep that text from being
    // interpreted as markup language.
    public class XmlCDataSection : XmlCharacterData
    {
        protected internal XmlCDataSection(string? data, XmlDocument doc) : base(data, doc)
        {
        }

        // Gets the name of the node.
        public override string Name
        {
            get
            {
                return OwnerDocument!.strCDataSectionName;
            }
        }

        // Gets the name of the node without the namespace prefix.
        public override string LocalName
        {
            get
            {
                return OwnerDocument!.strCDataSectionName;
            }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get
            {
                return XmlNodeType.CDATA;
            }
        }

        public override XmlNode? ParentNode
        {
            get
            {
                switch (parentNode!.NodeType)
                {
                    case XmlNodeType.Document:
                        return null;
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        XmlNode parent = parentNode.parentNode!;
                        while (parent.IsText)
                        {
                            parent = parent.parentNode!;
                        }
                        return parent;
                    default:
                        return parentNode;
                }
            }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateCDataSection(Data);
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteCData(Data);
        }

        // Saves the child nodes of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }

        internal override bool IsText
        {
            get
            {
                return true;
            }
        }

        public override XmlNode? PreviousText
        {
            get
            {
                if (parentNode != null && parentNode.IsText)
                {
                    return parentNode;
                }
                return null;
            }
        }
    }

    // From XmlComment.cs
    // Represents the content of an XML comment.
    public class XmlComment : XmlCharacterData
    {
        protected internal XmlComment(string? comment, XmlDocument doc) : base(comment, doc)
        {
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return OwnerDocument!.strCommentName; }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return OwnerDocument!.strCommentName; }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.Comment; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateComment(Data);
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteComment(Data);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }
    }

    // From XmlProcessingInstruction.cs
    // Represents a processing instruction, which XML defines to keep
    // processor-specific information in the text of the document.
    public class XmlProcessingInstruction : XmlLinkedNode
    {
        private readonly string _target;
        private string _data;

        protected internal XmlProcessingInstruction(string target, string? data, XmlDocument doc) : base(doc)
        {
            ArgumentException.ThrowIfNullOrEmpty(target);

            _target = target;
            _data = data ?? "";
        }

        // Gets the name of the node.
        public override string Name => _target;

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName => Name;

        // Gets or sets the value of the node.
        [AllowNull]
        public override string Value
        {
            get => _data;
            set { Data = value; } // uses Data instead of data so that event will be fired and null will be normalized to empty string
        }

        // Gets the target of the processing instruction.
        public string Target => _target;

        // Gets or sets the content of processing instruction,
        // excluding the target.
        public string Data
        {
            get => _data;
            set
            {
                XmlNode? parent = ParentNode;
                string val = value ?? "";
                BeforeChange(this, parent, parent);
                _data = val;
            }
        }

        // Gets or sets the concatenated values of the node and
        // all its children.
        public override string InnerText
        {
            get => _data;
            set { Data = value; } // uses Data instead of data so that event will be fired and null will be normalized to empty string
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType => XmlNodeType.ProcessingInstruction;

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateProcessingInstruction(_target, _data);
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteProcessingInstruction(_target, _data);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }
    }

    // From XmlDeclaration.cs
    // Represents the xml declaration nodes: <?xml version='1.0' ...?>
    public class XmlDeclaration : XmlLinkedNode
    {
        private const string YES = "yes";
        private const string NO = "no";

        private string _version;
        private string _encoding;
        private string _standalone;

        protected internal XmlDeclaration(string version, string? encoding, string? standalone, XmlDocument doc) : base(doc)
        {
            if (!IsValidXmlVersion(version))
                throw new ArgumentException(DomSR.Xdom_Version);
            if ((standalone != null) && (standalone.Length > 0))
                if ((standalone != YES) && (standalone != NO))
                    throw new ArgumentException(SR.Format(DomSR.Xdom_standalone, standalone));
            this.Encoding = encoding;
            this.Standalone = standalone;
            this.Version = version;
        }

        // The version attribute for <?xml version= '1.0' ... ?>
        public string Version
        {
            get { return _version; }
            internal set { _version = value; }
        }

        // Specifies the value of the encoding attribute, as for
        // <?xml version= '1.0' encoding= 'UTF-8' ?>
        public string Encoding
        {
            get { return _encoding; }
            set { _encoding = value ?? ""; }
        }

        // Specifies the value of the standalone attribute.
        public string Standalone
        {
            get { return _standalone; }
            set
            {
                if (value == null)
                    _standalone = "";
                else if (value.Length == 0 || value == YES || value == NO)
                    _standalone = value;
                else
                    throw new ArgumentException(SR.Format(DomSR.Xdom_standalone, value));
            }
        }

        public override string? Value
        {
            get { return InnerText; }
            set { InnerText = value!; }
        }

        // Gets or sets the concatenated values of the node and
        // all its children.
        public override string InnerText
        {
            get
            {
                var strb = new StringBuilder();
                strb.Append("version=\"");
                strb.Append(Version);
                strb.Append('"');
                if (Encoding.Length > 0)
                {
                    strb.Append(" encoding=\"");
                    strb.Append(Encoding);
                    strb.Append('"');
                }
                if (Standalone.Length > 0)
                {
                    strb.Append(" standalone=\"");
                    strb.Append(Standalone);
                    strb.Append('"');
                }
                return strb.ToString();
            }

            set
            {
                string? tempVersion;
                string? tempEncoding;
                string? tempStandalone;

                XmlLoader.ParseXmlDeclarationValue(value, out tempVersion, out tempEncoding, out tempStandalone);

                // .NET sets the values and, when one throws, puts the old ones
                // back in a catch block: here they are checked first instead.
                if (tempVersion != null && !IsValidXmlVersion(tempVersion))
                    throw new ArgumentException(DomSR.Xdom_Version);
                if (tempStandalone != null && tempStandalone.Length != 0 && tempStandalone != YES && tempStandalone != NO)
                    throw new ArgumentException(SR.Format(DomSR.Xdom_standalone, tempStandalone));

                Version = tempVersion!;
                if (tempEncoding != null)
                    Encoding = tempEncoding;
                if (tempStandalone != null)
                    Standalone = tempStandalone;
            }
        }

        // Gets the name of the node.
        public override string Name
        {
            get
            {
                return "xml";
            }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return Name; }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.XmlDeclaration; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateXmlDeclaration(Version, Encoding, Standalone);
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteProcessingInstruction(Name, InnerText);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing since the node doesn't have children.
        }

        private static bool IsValidXmlVersion(string ver)
        {
            return ver.Length >= 3 && ver[0] == '1' && ver[1] == '.' && XmlCharType.IsOnlyDigits(ver, 2, ver.Length - 2);
        }
    }

    // From XmlDocumentType.cs
    // Contains information associated with the document type declaration.
    public class XmlDocumentType : XmlLinkedNode
    {
        private readonly string _name;
        private readonly string? _publicId;
        private readonly string? _systemId;
        private readonly string? _internalSubset;
        private XmlNamedNodeMap? _entities;
        private XmlNamedNodeMap? _notations;

        // .NET parses the DTD here (with its DtdParser, which zero mode
        // doesn't have: see the header).
        protected internal XmlDocumentType(string name, string? publicId, string? systemId, string? internalSubset, XmlDocument doc) : base(doc)
        {
            _name = name;
            _publicId = publicId;
            _systemId = systemId;
            _internalSubset = internalSubset;
            if (!doc.IsLoading)
            {
                // what .NET's DTD parser leaves in the name table
                doc.NameTable.Add(name);
            }
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return _name; }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return _name; }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.DocumentType; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            return OwnerDocument.CreateDocumentType(_name, _publicId, _systemId, _internalSubset);
        }

        // Microsoft extensions
        // Gets a value indicating whether the node is read-only.
        public override bool IsReadOnly
        {
            get
            {
                return true;        // Make entities and notations readonly
            }
        }

        // Gets the collection of XmlEntity nodes declared in the document type declaration.
        public XmlNamedNodeMap Entities => _entities ??= new XmlNamedNodeMap(this);

        // Gets the collection of XmlNotation nodes present in the document type declaration.
        public XmlNamedNodeMap Notations => _notations ??= new XmlNamedNodeMap(this);

        // DOM Level 2

        // Gets the value of the public identifier on the DOCTYPE declaration.
        public string? PublicId
        {
            get { return _publicId; }
        }

        // Gets the value of
        // the system identifier on the DOCTYPE declaration.
        public string? SystemId
        {
            get { return _systemId; }
        }

        // Gets the entire value of the DTD internal subset
        // on the DOCTYPE declaration.
        public string? InternalSubset
        {
            get { return _internalSubset; }
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteDocType(_name, _publicId, _systemId, _internalSubset);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // Intentionally do nothing
        }
    }

    // From XmlEntityReference.cs
    // Represents an entity reference node.

    // <code>EntityReference</code> objects may be inserted into the structure
    // model when an entity reference is in the source document, or when the
    // user wishes to insert an entity reference. Note that  character
    // references and references to predefined entities are considered to be
    // expanded by the HTML or XML  processor so that characters are
    // represented by their Unicode equivalent rather than by an entity
    // reference. Moreover, the XML  processor may completely expand
    // references to entities while building the structure model, instead of
    // providing <code>EntityReference</code> objects. If it does provide such
    // objects, then for a given <code>EntityReference</code> node, it may be
    // that there is no <code>Entity</code> node representing the referenced
    // entity; but if such an <code>Entity</code> exists, then the child list
    // of the <code>EntityReference</code> node is the same as that of the
    // <code>Entity</code> node. As with the <code>Entity</code> node, all
    // descendants of the <code>EntityReference</code> are readonly.
    public class XmlEntityReference : XmlLinkedNode
    {
        private readonly string _name;
        private XmlLinkedNode? _lastChild;

        protected internal XmlEntityReference(string name, XmlDocument doc) : base(doc)
        {
            if (!doc.IsLoading)
            {
                if (name.Length > 0 && name[0] == '#')
                {
                    throw new ArgumentException(DomSR.Xdom_InvalidCharacter_EntityReference);
                }
            }
            _name = doc.NameTable.Add(name);
            doc.fEntRefNodesPresent = true;
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return _name; }
        }

        // Gets the name of the node without the namespace prefix.
        public override string LocalName
        {
            get { return _name; }
        }

        // Gets or sets the value of the node.
        public override string? Value
        {
            get
            {
                return null;
            }

            set
            {
                throw new InvalidOperationException(DomSR.Xdom_EntRef_SetVal);
            }
        }

        // Gets the type of the node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.EntityReference; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            XmlEntityReference eref = OwnerDocument.CreateEntityReference(_name);
            return eref;
        }

        // Gets a value indicating whether the node is read-only.
        public override bool IsReadOnly
        {
            get
            {
                return true;        // Make entity references readonly
            }
        }

        internal override bool IsContainer
        {
            get { return true; }
        }

        internal override void SetParent(XmlNode? node)
        {
            base.SetParent(node);
            if (LastNode == null && node != null && node != OwnerDocument)
            {
                //first time insert the entity reference into the tree, we should expand its children now
                XmlLoader loader = new XmlLoader();
                loader.ExpandEntityReference(this);
            }
        }

        internal override void SetParentForLoad(XmlNode node)
        {
            this.SetParent(node);
        }

        internal override XmlLinkedNode? LastNode
        {
            get
            {
                return _lastChild;
            }
            set { _lastChild = value; }
        }

        internal override bool IsValidChildType(XmlNodeType type)
        {
            switch (type)
            {
                case XmlNodeType.Element:
                case XmlNodeType.Text:
                case XmlNodeType.EntityReference:
                case XmlNodeType.Comment:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.CDATA:
                    return true;

                default:
                    return false;
            }
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteEntityRef(_name);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            // -- eventually will the fix. commented out waiting for finalizing on the issue.
            foreach (XmlNode n in this)
            {
                n.WriteTo(w);
            } //still use the old code to generate the output
        }

        public override string BaseURI
        {
            get
            {
                return OwnerDocument!.BaseURI;
            }
        }
    }

    // From XmlDocumentFragment.cs
    // Represents a lightweight object that is useful for tree insert
    // operations.
    public class XmlDocumentFragment : XmlNode
    {
        private XmlLinkedNode? _lastChild;

        protected internal XmlDocumentFragment(XmlDocument ownerDocument) : base()
        {
            if (ownerDocument == null)
                throw new ArgumentException(DomSR.Xdom_Node_Null_Doc);
            parentNode = ownerDocument;
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return OwnerDocument!.strDocumentFragmentName; }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return OwnerDocument!.strDocumentFragmentName; }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.DocumentFragment; }
        }

        // Gets the parent of this node (for nodes that can have parents).
        public override XmlNode? ParentNode
        {
            get { return null; }
        }

        // Gets the XmlDocument that contains this node.
        public override XmlDocument OwnerDocument
        {
            get
            {
                return (XmlDocument)parentNode!;
            }
        }

        // Gets or sets the markup representing just
        // the children of this node.
        public override string InnerXml
        {
            get
            {
                return base.InnerXml;
            }
            set
            {
                RemoveAll();
                XmlLoader loader = new XmlLoader();
                //Hack that the content is the same element
                loader.ParsePartialContent(this, value, XmlNodeType.Element);
            }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);

            XmlDocument doc = OwnerDocument;
            XmlDocumentFragment clone = doc.CreateDocumentFragment();
            if (deep)
                clone.CopyChildren(doc, this, deep);
            return clone;
        }

        internal override bool IsContainer
        {
            get { return true; }
        }

        internal override XmlLinkedNode? LastNode
        {
            get { return _lastChild; }
            set { _lastChild = value; }
        }

        internal override bool IsValidChildType(XmlNodeType type)
        {
            switch (type)
            {
                case XmlNodeType.Element:
                case XmlNodeType.Text:
                case XmlNodeType.EntityReference:
                case XmlNodeType.Comment:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.CDATA:
                    return true;
                case XmlNodeType.XmlDeclaration:
                    //if there is an XmlDeclaration node, it has to be the first node;
                    XmlNode? firstNode = FirstChild;
                    if (firstNode == null || firstNode.NodeType != XmlNodeType.XmlDeclaration)
                        return true;
                    else
                        return false; //not allowed to insert a second XmlDeclaration node
                default:
                    return false;
            }
        }

        internal override bool CanInsertAfter(XmlNode newChild, XmlNode? refChild)
        {
            Debug.Assert(newChild != null); //should be checked that newChild is not null before this function call
            if (newChild.NodeType == XmlNodeType.XmlDeclaration)
            {
                if (refChild == null)
                {
                    //append at the end
                    return (LastNode == null);
                }
                else
                    return false;
            }
            return true;
        }

        internal override bool CanInsertBefore(XmlNode newChild, XmlNode? refChild)
        {
            Debug.Assert(newChild != null); //should be checked that newChild is not null before this function call
            if (newChild.NodeType == XmlNodeType.XmlDeclaration)
            {
                return (refChild == null || refChild == FirstChild);
            }
            return true;
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            WriteContentTo(w);
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            foreach (XmlNode n in this)
            {
                n.WriteTo(w);
            }
        }
    }

    // From XmlElement.cs
    // Represents an element.
    public class XmlElement : XmlLinkedNode
    {
        private XmlName _name;
        private XmlAttributeCollection? _attributes;
        private XmlLinkedNode? _lastChild; // == this for empty elements otherwise it is the last child

        internal XmlElement(XmlName name, bool empty, XmlDocument doc) : base(doc)
        {
            Debug.Assert(name != null);
            this.parentNode = null;
            if (!doc.IsLoading)
            {
                XmlDocument.CheckName(name.Prefix);
                XmlDocument.CheckName(name.LocalName);
            }
            if (name.LocalName.Length == 0)
                throw new ArgumentException(DomSR.Xdom_Empty_LocalName);
            _name = name;
            if (empty)
            {
                _lastChild = this;
            }
        }

        protected internal XmlElement(string? prefix, string localName, string? namespaceURI, XmlDocument doc)
        : this(doc.AddXmlName(prefix, localName, namespaceURI), true, doc)
        {
        }

        internal XmlName XmlName
        {
            get { return _name; }
            set { _name = value; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            Debug.Assert(OwnerDocument != null);
            XmlDocument doc = OwnerDocument;
            bool OrigLoadingStatus = doc.IsLoading;
            doc.IsLoading = true;
            XmlElement element = doc.CreateElement(Prefix, LocalName, NamespaceURI);
            doc.IsLoading = OrigLoadingStatus;
            if (element.IsEmpty != this.IsEmpty)
                element.IsEmpty = this.IsEmpty;

            if (HasAttributes)
            {
                foreach (XmlAttribute attr in Attributes)
                {
                    XmlAttribute newAttr = (XmlAttribute)(attr.CloneNode(true));
                    element.Attributes.InternalAppendAttribute(newAttr);
                }
            }

            if (deep)
                element.CopyChildren(doc, this, deep);

            return element;
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return _name.Name; }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return _name.LocalName; }
        }

        // Gets the namespace URI of this node.
        public override string NamespaceURI
        {
            get { return _name.NamespaceURI; }
        }

        // Gets or sets the namespace prefix of this node.
        public override string Prefix
        {
            get { return _name.Prefix; }
            set { _name = _name.OwnerDocument.AddXmlName(value, LocalName, NamespaceURI); }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.Element; }
        }

        public override XmlNode? ParentNode
        {
            get
            {
                return this.parentNode;
            }
        }

        // Gets the XmlDocument that contains this node.
        public override XmlDocument OwnerDocument
        {
            get
            {
                return _name.OwnerDocument;
            }
        }

        internal override bool IsContainer
        {
            get { return true; }
        }

        //the function is provided only at Load time to speed up Load process
        internal override XmlNode AppendChildForLoad(XmlNode newChild, XmlDocument doc)
        {
            XmlLinkedNode newNode = (XmlLinkedNode)newChild;

            if (_lastChild == null
                || _lastChild == this)
            { // if LastNode == null
                newNode.next = newNode;
                _lastChild = newNode; // LastNode = newNode;
                newNode.SetParentForLoad(this);
            }
            else
            {
                XmlLinkedNode refNode = _lastChild; // refNode = LastNode;
                newNode.next = refNode.next;
                refNode.next = newNode;
                _lastChild = newNode; // LastNode = newNode;
                if (refNode.IsText
                    && newNode.IsText)
                {
                    NestTextNodes(refNode, newNode);
                }
                else
                {
                    newNode.SetParentForLoad(this);
                }
            }

            doc.AfterChangeForLoad(newNode);

            return newNode;
        }

        // Gets or sets whether the element does not have any children.
        public bool IsEmpty
        {
            get
            {
                return _lastChild == this;
            }

            set
            {
                if (value)
                {
                    if (_lastChild != this)
                    {
                        RemoveAllChildren();
                        _lastChild = this;
                    }
                }
                else
                {
                    if (_lastChild == this)
                    {
                        _lastChild = null;
                    }
                }
            }
        }

        internal override XmlLinkedNode? LastNode
        {
            get
            {
                return _lastChild == this ? null : _lastChild;
            }

            set
            {
                _lastChild = value;
            }
        }

        internal override bool IsValidChildType(XmlNodeType type)
        {
            switch (type)
            {
                case XmlNodeType.Element:
                case XmlNodeType.Text:
                case XmlNodeType.EntityReference:
                case XmlNodeType.Comment:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.CDATA:
                    return true;

                default:
                    return false;
            }
        }

        // Gets a XmlAttributeCollection containing the list of attributes for this node.
        public override XmlAttributeCollection Attributes
        {
            get
            {
                _attributes ??= new XmlAttributeCollection(this);
                return _attributes;
            }
        }

        // Gets a value indicating whether the current node
        // has any attributes.
        public virtual bool HasAttributes
        {
            get
            {
                if (_attributes == null)
                    return false;
                else
                    return _attributes.Count > 0;
            }
        }

        // Returns the value for the attribute with the specified name.
        public virtual string GetAttribute(string name)
        {
            XmlAttribute? attr = GetAttributeNode(name);
            if (attr != null)
                return attr.Value;
            return "";
        }

        // Sets the value of the attribute
        // with the specified name.
        public virtual void SetAttribute(string name, string? value)
        {
            XmlAttribute? attr = GetAttributeNode(name);
            if (attr == null)
            {
                attr = OwnerDocument.CreateAttribute(name);
                attr.Value = value;
                Attributes.InternalAppendAttribute(attr);
            }
            else
            {
                attr.Value = value;
            }
        }

        // Removes an attribute by name.
        public virtual void RemoveAttribute(string name)
        {
            if (HasAttributes)
                Attributes.RemoveNamedItem(name);
        }

        // Returns the XmlAttribute with the specified name.
        public virtual XmlAttribute? GetAttributeNode(string name)
        {
            if (HasAttributes)
                return Attributes[name];
            return null;
        }

        // Adds the specified XmlAttribute.
        public virtual XmlAttribute? SetAttributeNode(XmlAttribute newAttr)
        {
            if (newAttr.OwnerElement != null)
                throw new InvalidOperationException(DomSR.Xdom_Attr_InUse);
            return (XmlAttribute)Attributes.SetNamedItem(newAttr);
        }

        // Removes the specified XmlAttribute.
        public virtual XmlAttribute? RemoveAttributeNode(XmlAttribute oldAttr)
        {
            if (HasAttributes)
                return (XmlAttribute?)Attributes.Remove(oldAttr);
            return null;
        }

        // Returns a XmlNodeList containing
        // a list of all descendant elements that match the specified name.
        public virtual XmlNodeList GetElementsByTagName(string name)
        {
            return new XmlElementList(this, name);
        }

        //
        // DOM Level 2
        //

        // Returns the value for the attribute with the specified LocalName and NamespaceURI.
        public virtual string GetAttribute(string localName, string? namespaceURI)
        {
            XmlAttribute? attr = GetAttributeNode(localName, namespaceURI);
            if (attr != null)
                return attr.Value;
            return "";
        }

        // Sets the value of the attribute with the specified name
        // and namespace.
        public virtual string? SetAttribute(string localName, string? namespaceURI, string? value)
        {
            XmlAttribute? attr = GetAttributeNode(localName, namespaceURI);
            if (attr == null)
            {
                attr = OwnerDocument.CreateAttribute("", localName, namespaceURI);
                attr.Value = value;
                Attributes.InternalAppendAttribute(attr);
            }
            else
            {
                attr.Value = value;
            }

            return value;
        }

        // Removes an attribute specified by LocalName and NamespaceURI.
        public virtual void RemoveAttribute(string localName, string? namespaceURI)
        {
            //Debug.Assert(namespaceURI != null);
            RemoveAttributeNode(localName, namespaceURI);
        }

        // Returns the XmlAttribute with the specified LocalName and NamespaceURI.
        public virtual XmlAttribute? GetAttributeNode(string localName, string? namespaceURI)
        {
            //Debug.Assert(namespaceURI != null);
            if (HasAttributes)
                return Attributes[localName, namespaceURI];
            return null;
        }

        // Adds the specified XmlAttribute.
        public virtual XmlAttribute SetAttributeNode(string localName, string? namespaceURI)
        {
            XmlAttribute? attr = GetAttributeNode(localName, namespaceURI);
            if (attr == null)
            {
                attr = OwnerDocument.CreateAttribute("", localName, namespaceURI);
                Attributes.InternalAppendAttribute(attr);
            }
            return attr;
        }

        // Removes the XmlAttribute specified by LocalName and NamespaceURI.
        public virtual XmlAttribute? RemoveAttributeNode(string localName, string? namespaceURI)
        {
            //Debug.Assert(namespaceURI != null);
            if (HasAttributes)
            {
                XmlAttribute? attr = GetAttributeNode(localName, namespaceURI);
                Attributes.Remove(attr);
                return attr;
            }
            return null;
        }

        // Returns a XmlNodeList containing
        // a list of all descendant elements that match the specified name.
        public virtual XmlNodeList GetElementsByTagName(string localName, string namespaceURI)
        {
            //Debug.Assert(namespaceURI != null);
            return new XmlElementList(this, localName, namespaceURI);
        }

        // Determines whether the current node has the specified attribute.
        public virtual bool HasAttribute(string name)
        {
            return GetAttributeNode(name) != null;
        }

        // Determines whether the current node has the specified
        // attribute from the specified namespace.
        public virtual bool HasAttribute(string localName, string? namespaceURI)
        {
            return GetAttributeNode(localName, namespaceURI) != null;
        }

        // Saves the current node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            if (GetType() == typeof(XmlElement))
            {
                // Use the non-recursive version (for XmlElement only)
                WriteElementTo(w, this);
            }
            else
            {
                // Use the (potentially) recursive version
                WriteStartElement(w);

                if (IsEmpty)
                {
                    w.WriteEndElement();
                }
                else
                {
                    WriteContentTo(w);
                    w.WriteFullEndElement();
                }
            }
        }

        // This method is copied from System.Xml.Linq.ElementWriter.WriteElement but adapted to DOM
        private static void WriteElementTo(XmlWriter writer, XmlElement el)
        {
            XmlElement? e = el;
            XmlNode root = e;
            XmlNode? n = e;

            while (true)
            {
                e = n as XmlElement;
                // Only use the inlined write logic for XmlElement, not for derived classes
                if (e != null && e.GetType() == typeof(XmlElement))
                {
                    // Write the element
                    e.WriteStartElement(writer);
                    // Write the element's content
                    if (e.IsEmpty)
                    {
                        // No content; use a short end element <a />
                        writer.WriteEndElement();
                    }
                    else if (e._lastChild == null)
                    {
                        // No actual content; use a full end element <a></a>
                        writer.WriteFullEndElement();
                    }
                    else
                    {
                        // There are child node(s); move to first child
                        n = e.FirstChild;
                        Debug.Assert(n != null);
                        continue;
                    }
                }
                else
                {
                    // Use virtual dispatch (might recurse)
                    n.WriteTo(writer);
                }
                // Go back to the parent after writing the last child
                while (n != root && n == n.ParentNode!.LastChild)
                {
                    n = n.ParentNode;
                    Debug.Assert(n != null);
                    writer.WriteFullEndElement();
                }
                if (n == root)
                    break;
                n = n.NextSibling;
                Debug.Assert(n != null);
            }
        }

        // Writes the start of the element (and its attributes) to the specified writer
        private void WriteStartElement(XmlWriter w)
        {
            w.WriteStartElement(Prefix, LocalName, NamespaceURI);

            if (HasAttributes)
            {
                XmlAttributeCollection attrs = Attributes;
                for (int i = 0; i < attrs.Count; i += 1)
                {
                    XmlAttribute attr = attrs[i];
                    attr.WriteTo(w);
                }
            }
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            for (XmlNode? node = FirstChild; node != null; node = node.NextSibling)
            {
                node.WriteTo(w);
            }
        }

        // Removes the attribute node with the specified index from the attribute collection.
        public virtual XmlNode? RemoveAttributeAt(int i)
        {
            if (HasAttributes)
                return _attributes!.RemoveAt(i);
            return null;
        }

        // Removes all attributes from the element.
        public virtual void RemoveAllAttributes()
        {
            if (HasAttributes)
            {
                _attributes!.RemoveAll();
            }
        }

        // Removes all the children and/or attributes
        // of the current node.
        public override void RemoveAll()
        {
            //remove all the children
            base.RemoveAll();
            //remove all the attributes
            RemoveAllAttributes();
        }

        internal void RemoveAllChildren()
        {
            base.RemoveAll();
        }

        // Gets or sets the markup representing just
        // the children of this node.
        public override string InnerXml
        {
            get
            {
                return base.InnerXml;
            }
            set
            {
                RemoveAllChildren();
                XmlLoader loader = new XmlLoader();
                loader.LoadInnerXmlElement(this, value);
            }
        }

        // Gets or sets the concatenated values of the
        // node and all its children.
        public override string InnerText
        {
            get
            {
                return base.InnerText;
            }
            set
            {
                XmlLinkedNode? linkedNode = LastNode;
                if (linkedNode != null && //there is one child
                    linkedNode.NodeType == XmlNodeType.Text && //which is text node
                    linkedNode.next == linkedNode) // and it is the only child
                {
                    //this branch is for perf reason, event fired when TextNode.Value is changed.
                    linkedNode.Value = value;
                }
                else
                {
                    RemoveAllChildren();
                    AppendChild(OwnerDocument.CreateTextNode(value));
                }
            }
        }

        public override XmlNode? NextSibling
        {
            get
            {
                if (this.parentNode != null
                    && this.parentNode.LastNode != this)
                    return next;
                return null;
            }
        }

        internal override void SetParent(XmlNode? node)
        {
            this.parentNode = node;
        }
    }

    // From XmlAttribute.cs
    // Represents an attribute of the XMLElement object. Valid and default
    // values for the attribute are defined in a DTD or schema.
    public class XmlAttribute : XmlNode
    {
        private XmlName _name;
        private XmlLinkedNode? _lastChild;

        internal XmlAttribute(XmlName name, XmlDocument doc) : base(doc)
        {
            Debug.Assert(name != null);
            Debug.Assert(doc != null);
            this.parentNode = null;
            if (!doc.IsLoading)
            {
                XmlDocument.CheckName(name.Prefix);
                XmlDocument.CheckName(name.LocalName);
            }
            if (name.LocalName.Length == 0)
                throw new ArgumentException(DomSR.Xdom_Attr_Name);
            _name = name;
        }

        internal int LocalNameHash
        {
            get { return _name.HashCode; }
        }

        protected internal XmlAttribute(string? prefix, string localName, string? namespaceURI, XmlDocument doc)
        : this(doc.AddAttrXmlName(prefix, localName, namespaceURI), doc)
        {
        }

        internal XmlName XmlName
        {
            get { return _name; }
            set { _name = value; }
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            // CloneNode for attributes is deep irrespective of parameter 'deep' value
            Debug.Assert(OwnerDocument != null);
            XmlDocument doc = OwnerDocument;
            XmlAttribute attr = doc.CreateAttribute(Prefix, LocalName, NamespaceURI);
            attr.CopyChildren(doc, this, true);
            return attr;
        }

        // Gets the parent of this node (for nodes that can have parents).
        public override XmlNode? ParentNode
        {
            get { return null; }
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return _name.Name; }
        }

        // Gets the name of the node without the namespace prefix.
        public override string LocalName
        {
            get { return _name.LocalName; }
        }

        // Gets the namespace URI of this node.
        public override string NamespaceURI
        {
            get { return _name.NamespaceURI; }
        }

        // Gets or sets the namespace prefix of this node.
        public override string Prefix
        {
            get { return _name.Prefix; }
            set { _name = _name.OwnerDocument.AddAttrXmlName(value, LocalName, NamespaceURI); }
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.Attribute; }
        }

        // Gets the XmlDocument that contains this node.
        public override XmlDocument OwnerDocument
        {
            get
            {
                return _name.OwnerDocument;
            }
        }

        // Gets or sets the value of the node.
        [AllowNull]
        public override string Value
        {
            get { return InnerText; }
            set { InnerText = value!; } //use InnerText which has perf optimization
        }

        internal override bool IsContainer
        {
            get { return true; }
        }

        //the function is provided only at Load time to speed up Load process
        internal override XmlNode AppendChildForLoad(XmlNode newChild, XmlDocument doc)
        {
            XmlLinkedNode newNode = (XmlLinkedNode)newChild;

            if (_lastChild == null)
            { // if LastNode == null
                newNode.next = newNode;
                _lastChild = newNode;
                newNode.SetParentForLoad(this);
            }
            else
            {
                XmlLinkedNode refNode = _lastChild; // refNode = LastNode;
                newNode.next = refNode.next;
                refNode.next = newNode;
                _lastChild = newNode; // LastNode = newNode;
                if (refNode.IsText
                    && newNode.IsText)
                {
                    NestTextNodes(refNode, newNode);
                }
                else
                {
                    newNode.SetParentForLoad(this);
                }
            }

            doc.AfterChangeForLoad(newNode);

            return newNode;
        }

        internal override XmlLinkedNode? LastNode
        {
            get { return _lastChild; }
            set { _lastChild = value; }
        }

        internal override bool IsValidChildType(XmlNodeType type)
        {
            return (type == XmlNodeType.Text) || (type == XmlNodeType.EntityReference);
        }

        // Gets a value indicating whether the value was explicitly set.
        public virtual bool Specified
        {
            get { return true; }
        }

        // Gets the XmlElement node that contains this attribute.
        public virtual XmlElement? OwnerElement
        {
            get
            {
                return parentNode as XmlElement;
            }
        }

        // Gets or sets the markup representing just the children of this node.
        public override string InnerXml
        {
            set
            {
                RemoveAll();
                XmlLoader loader = new XmlLoader();
                loader.LoadInnerXmlAttribute(this, value);
            }
        }

        // Saves the node to the specified XmlWriter.
        public override void WriteTo(XmlWriter w)
        {
            w.WriteStartAttribute(Prefix, LocalName, NamespaceURI);
            WriteContentTo(w);
            w.WriteEndAttribute();
        }

        // Saves all the children of the node to the specified XmlWriter.
        public override void WriteContentTo(XmlWriter w)
        {
            for (XmlNode? node = FirstChild; node != null; node = node.NextSibling)
            {
                node.WriteTo(w);
            }
        }

        public override string BaseURI
        {
            get
            {
                if (OwnerElement != null)
                    return OwnerElement.BaseURI;
                return "";
            }
        }

        internal override void SetParent(XmlNode? node)
        {
            this.parentNode = node;
        }

        internal bool IsNamespace
        {
            get
            {
                return Ref.Equal(_name.NamespaceURI, _name.OwnerDocument.strReservedXmlns);
            }
        }
    }

    // From XmlNamedNodemap.cs and XmlNamedNodeMap.SmallXmlNodeList.cs
    // Represents a collection of nodes that can be accessed by name or index.
    public class XmlNamedNodeMap : IEnumerable
    {
        internal XmlNode parent;
        internal SmallXmlNodeList nodes;

        internal XmlNamedNodeMap(XmlNode parent)
        {
            this.parent = parent;
        }

        // Retrieves a XmlNode specified by name.
        public virtual XmlNode? GetNamedItem(string name)
        {
            int offset = FindNodeOffset(name);
            if (offset >= 0)
                return (XmlNode)nodes[offset];
            return null;
        }

        // Adds a XmlNode using its Name property
        public virtual XmlNode? SetNamedItem(XmlNode? node)
        {
            if (node == null)
                return null;

            int offset = FindNodeOffset(node.LocalName, node.NamespaceURI);
            if (offset == -1)
            {
                AddNode(node);
                return null;
            }
            else
            {
                return ReplaceNodeAt(offset, node);
            }
        }

        // Removes the node specified by name.
        public virtual XmlNode? RemoveNamedItem(string name)
        {
            int offset = FindNodeOffset(name);
            if (offset >= 0)
            {
                return RemoveNodeAt(offset);
            }
            return null;
        }

        // Gets the number of nodes in this XmlNamedNodeMap.
        public virtual int Count
        {
            get
            {
                return nodes.Count;
            }
        }

        // Retrieves the node at the specified index in this XmlNamedNodeMap.
        public virtual XmlNode? Item(int index)
        {
            if (index < 0 || index >= nodes.Count)
                return null;
            return (XmlNode)nodes[index];
        }

        //
        // DOM Level 2
        //

        // Retrieves a node specified by LocalName and NamespaceURI.
        public virtual XmlNode? GetNamedItem(string localName, string? namespaceURI)
        {
            int offset = FindNodeOffset(localName, namespaceURI);
            if (offset >= 0)
                return (XmlNode)nodes[offset];
            return null;
        }

        // Removes a node specified by local name and namespace URI.
        public virtual XmlNode? RemoveNamedItem(string localName, string? namespaceURI)
        {
            int offset = FindNodeOffset(localName, namespaceURI);
            if (offset >= 0)
            {
                return RemoveNodeAt(offset);
            }
            return null;
        }

        public virtual IEnumerator GetEnumerator()
        {
            return nodes.GetEnumerator();
        }

        internal int FindNodeOffset(string name)
        {
            int c = this.Count;
            for (int i = 0; i < c; i++)
            {
                XmlNode node = (XmlNode)nodes[i];

                if (name == node.Name)
                    return i;
            }

            return -1;
        }

        internal int FindNodeOffset(string localName, string? namespaceURI)
        {
            int c = this.Count;
            for (int i = 0; i < c; i++)
            {
                XmlNode node = (XmlNode)nodes[i];

                if (node.LocalName == localName && node.NamespaceURI == namespaceURI)
                    return i;
            }

            return -1;
        }

        internal virtual XmlNode AddNode(XmlNode node)
        {
            XmlNode? oldParent;
            if (node.NodeType == XmlNodeType.Attribute)
                oldParent = ((XmlAttribute)node).OwnerElement;
            else
                oldParent = node.ParentNode;

            bool notify = parent.BeforeChange(node, oldParent, parent);

            nodes.Add(node);
            node.SetParent(parent);

            if (notify)
                parent.AfterChange(node, true);

            return node;
        }

        internal virtual XmlNode AddNodeForLoad(XmlNode node, XmlDocument doc)
        {
            nodes.Add(node);
            node.SetParent(parent);
            doc.AfterChangeForLoad(node);
            return node;
        }

        internal virtual XmlNode RemoveNodeAt(int i)
        {
            XmlNode oldNode = (XmlNode)nodes[i];

            bool notify = parent.BeforeChange(oldNode, parent, null);

            nodes.RemoveAt(i);
            oldNode.SetParent(null);

            if (notify)
                parent.AfterChange(oldNode, false);

            return oldNode;
        }

        internal XmlNode ReplaceNodeAt(int i, XmlNode node)
        {
            XmlNode oldNode = RemoveNodeAt(i);
            InsertNodeAt(i, node);
            return oldNode;
        }

        internal virtual XmlNode InsertNodeAt(int i, XmlNode node)
        {
            XmlNode? oldParent;
            if (node.NodeType == XmlNodeType.Attribute)
                oldParent = ((XmlAttribute)node).OwnerElement;
            else
                oldParent = node.ParentNode;

            bool notify = parent.BeforeChange(node, oldParent, parent);

            nodes.Insert(i, node);
            node.SetParent(parent);

            if (notify)
                parent.AfterChange(node, true);

            return node;
        }

        // Optimized to minimize space in the zero or one element cases.
        internal struct SmallXmlNodeList
        {
            // If field is null, that represents an empty list.
            // If field is non-null, but not a List, then it represents a single value.
            // Otherwise it's a List that may contain any number of values
            private object? _field;

            public int Count
            {
                get
                {
                    if (_field == null)
                        return 0;

                    List<object>? list = _field as List<object>;
                    if (list != null)
                        return list.Count;

                    return 1;
                }
            }

            public object this[int index]
            {
                get
                {
                    if (_field == null)
                        throw new ArgumentOutOfRangeException(nameof(index));

                    List<object>? list = _field as List<object>;
                    if (list != null)
                        return list[index];

                    ArgumentOutOfRangeException.ThrowIfNotEqual(index, 0);

                    return _field;
                }
            }

            public void Add(object value)
            {
                if (_field == null)
                {
                    _field = value;
                    return;
                }

                List<object>? list = _field as List<object>;
                if (list != null)
                {
                    list.Add(value);
                }
                else
                {
                    list = new List<object>();
                    list.Add(_field);
                    list.Add(value);
                    _field = list;
                }
            }

            public void RemoveAt(int index)
            {
                if (_field == null)
                    throw new ArgumentOutOfRangeException(nameof(index));

                List<object>? list = _field as List<object>;
                if (list != null)
                {
                    list.RemoveAt(index);
                    return;
                }

                ArgumentOutOfRangeException.ThrowIfNotEqual(index, 0);

                _field = null;
            }

            public void Insert(int index, object value)
            {
                if (_field == null)
                {
                    ArgumentOutOfRangeException.ThrowIfNotEqual(index, 0);
                    Add(value);
                    return;
                }

                List<object>? list = _field as List<object>;
                if (list != null)
                {
                    list.Insert(index, value);
                    return;
                }

                if (index == 0)
                {
                    list = new List<object>();
                    list.Add(value);
                    list.Add(_field);
                    _field = list;
                }
                else if (index == 1)
                {
                    list = new List<object>();
                    list.Add(_field);
                    list.Add(value);
                    _field = list;
                }
                else
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
            }

            private sealed class SingleObjectEnumerator : IEnumerator
            {
                private readonly object _loneValue;
                private int _position = -1;

                public SingleObjectEnumerator(object value)
                {
                    _loneValue = value;
                }

                public object Current
                {
                    get
                    {
                        if (_position != 0)
                        {
                            throw new InvalidOperationException();
                        }
                        return _loneValue;
                    }
                }

                public bool MoveNext()
                {
                    if (_position < 0)
                    {
                        _position = 0;
                        return true;
                    }
                    _position = 1;
                    return false;
                }

                public void Reset()
                {
                    _position = -1;
                }
            }

            public IEnumerator GetEnumerator()
            {
                if (_field == null)
                {
                    return new EmptyEnumerator();
                }

                List<object>? list = _field as List<object>;
                if (list != null)
                {
                    return list.GetEnumerator();
                }

                return new SingleObjectEnumerator(_field);
            }
        }
    }

    // From XmlAttributeCollection.cs
    // Represents a collection of attributes that can be accessed by name or index.
    public sealed class XmlAttributeCollection : XmlNamedNodeMap, ICollection
    {
        internal XmlAttributeCollection(XmlNode parent) : base(parent)
        {
        }

        // Gets the attribute with the specified index.
        [System.Runtime.CompilerServices.IndexerName("ItemOf")]
        public XmlAttribute this[int i]
        {
            get
            {
                // .NET catches the ArgumentOutOfRangeException of nodes[i]
                if ((uint)i >= (uint)nodes.Count)
                    throw new IndexOutOfRangeException(DomSR.Xdom_IndexOutOfRange);
                return (XmlAttribute)nodes[i];
            }
        }

        // Gets the attribute with the specified name.
        [System.Runtime.CompilerServices.IndexerName("ItemOf")]
        public XmlAttribute? this[string name]
        {
            get
            {
                int hash = XmlName.GetHashCode(name);

                for (int i = 0; i < nodes.Count; i++)
                {
                    XmlAttribute node = (XmlAttribute)nodes[i];

                    if (hash == node.LocalNameHash
                        && name == node.Name)
                    {
                        return node;
                    }
                }

                return null;
            }
        }

        // Gets the attribute with the specified LocalName and NamespaceUri.
        [System.Runtime.CompilerServices.IndexerName("ItemOf")]
        public XmlAttribute? this[string localName, string? namespaceURI]
        {
            get
            {
                int hash = XmlName.GetHashCode(localName);

                for (int i = 0; i < nodes.Count; i++)
                {
                    XmlAttribute node = (XmlAttribute)nodes[i];

                    if (hash == node.LocalNameHash
                        && localName == node.LocalName
                        && namespaceURI == node.NamespaceURI)
                    {
                        return node;
                    }
                }

                return null;
            }
        }

        internal int FindNodeOffset(XmlAttribute node)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                XmlAttribute tmp = (XmlAttribute)nodes[i];

                if (tmp.LocalNameHash == node.LocalNameHash
                    && tmp.Name == node.Name
                    && tmp.NamespaceURI == node.NamespaceURI)
                {
                    return i;
                }
            }
            return -1;
        }

        // Adds a XmlNode using its Name property
        public override XmlNode? SetNamedItem(XmlNode? node)
        {
            if (node == null)
                return null;

            if (!(node is XmlAttribute))
                throw new ArgumentException(DomSR.Xdom_AttrCol_Object);

            int offset = FindNodeOffset(node.LocalName, node.NamespaceURI);
            if (offset == -1)
            {
                return InternalAppendAttribute((XmlAttribute)node);
            }
            else
            {
                XmlNode oldNode = base.RemoveNodeAt(offset);
                InsertNodeAt(offset, node);
                return oldNode;
            }
        }

        // Inserts the specified node as the first node in the collection.
        public XmlAttribute Prepend(XmlAttribute node)
        {
            if (node.OwnerDocument != null && node.OwnerDocument != parent.OwnerDocument)
                throw new ArgumentException(DomSR.Xdom_NamedNode_Context);

            if (node.OwnerElement != null)
                Detach(node);

            RemoveDuplicateAttribute(node);

            InsertNodeAt(0, node);
            return node;
        }

        // Inserts the specified node as the last node in the collection.
        public XmlAttribute Append(XmlAttribute node)
        {
            XmlDocument doc = node.OwnerDocument;
            if (doc == null || !doc.IsLoading)
            {
                if (doc != null && doc != parent.OwnerDocument)
                {
                    throw new ArgumentException(DomSR.Xdom_NamedNode_Context);
                }
                if (node.OwnerElement != null)
                {
                    Detach(node);
                }
                AddNode(node);
            }
            else
            {
                base.AddNodeForLoad(node, doc);
            }
            return node;
        }

        // Inserts the specified attribute immediately before the specified reference attribute.
        public XmlAttribute InsertBefore(XmlAttribute newNode, XmlAttribute? refNode)
        {
            if (newNode == refNode)
                return newNode;

            if (refNode == null)
                return Append(newNode);

            if (refNode.OwnerElement != parent)
                throw new ArgumentException(DomSR.Xdom_AttrCol_Insert);

            if (newNode.OwnerDocument != null && newNode.OwnerDocument != parent.OwnerDocument)
                throw new ArgumentException(DomSR.Xdom_NamedNode_Context);

            if (newNode.OwnerElement != null)
                Detach(newNode);

            int offset = FindNodeOffset(refNode.LocalName, refNode.NamespaceURI);
            Debug.Assert(offset != -1); // the if statement above guarantees that the ref node is in the collection

            int dupoff = RemoveDuplicateAttribute(newNode);
            if (dupoff >= 0 && dupoff < offset)
                offset--;
            InsertNodeAt(offset, newNode);

            return newNode;
        }

        // Inserts the specified attribute immediately after the specified reference attribute.
        public XmlAttribute InsertAfter(XmlAttribute newNode, XmlAttribute? refNode)
        {
            if (newNode == refNode)
                return newNode;

            if (refNode == null)
                return Prepend(newNode);

            if (refNode.OwnerElement != parent)
                throw new ArgumentException(DomSR.Xdom_AttrCol_Insert);

            if (newNode.OwnerDocument != null && newNode.OwnerDocument != parent.OwnerDocument)
                throw new ArgumentException(DomSR.Xdom_NamedNode_Context);

            if (newNode.OwnerElement != null)
                Detach(newNode);

            int offset = FindNodeOffset(refNode.LocalName, refNode.NamespaceURI);
            Debug.Assert(offset != -1); // the if statement above guarantees that the ref node is in the collection

            int dupoff = RemoveDuplicateAttribute(newNode);
            if (dupoff >= 0 && dupoff <= offset)
                offset--;
            InsertNodeAt(offset + 1, newNode);

            return newNode;
        }

        // Removes the specified attribute node from the map.
        public XmlAttribute? Remove(XmlAttribute? node)
        {
            int cNodes = nodes.Count;
            for (int offset = 0; offset < cNodes; offset++)
            {
                if (nodes[offset] == node)
                {
                    RemoveNodeAt(offset);
                    return node;
                }
            }
            return null;
        }

        // Removes the attribute node with the specified index from the map.
        public XmlAttribute? RemoveAt(int i)
        {
            if (i < 0 || i >= Count)
                return null;

            return (XmlAttribute)RemoveNodeAt(i);
        }

        // Removes all attributes from the map.
        public void RemoveAll()
        {
            int n = Count;
            while (n > 0)
            {
                n--;
                RemoveAt(n);
            }
        }

        void ICollection.CopyTo(Array array, int index)
        {
            for (int i = 0, max = Count; i < max; i++, index++)
            {
                ((object[])array)[index] = nodes[i];
            }
        }

        bool ICollection.IsSynchronized
        {
            get { return false; }
        }

        object ICollection.SyncRoot
        {
            get { return this; }
        }

        int ICollection.Count
        {
            get { return base.Count; }
        }

        public void CopyTo(XmlAttribute[] array, int index)
        {
            for (int i = 0, max = Count; i < max; i++, index++)
                array[index] = (XmlAttribute)(((XmlNode)nodes[i]).CloneNode(true));
        }

        internal override XmlNode AddNode(XmlNode node)
        {
            //should be sure by now that the node doesn't have the same name with an existing node in the collection
            RemoveDuplicateAttribute((XmlAttribute)node);
            XmlNode retNode = base.AddNode(node);
            Debug.Assert(retNode is XmlAttribute);
            return retNode;
        }

        internal static void Detach(XmlAttribute attr)
        {
            attr.OwnerElement!.Attributes.Remove(attr);
        }

        internal int RemoveDuplicateAttribute(XmlAttribute attr)
        {
            int ind = FindNodeOffset(attr.LocalName, attr.NamespaceURI);
            if (ind != -1)
            {
                base.RemoveNodeAt(ind);
            }
            return ind;
        }

        internal XmlAttribute InternalAppendAttribute(XmlAttribute node)
        {
            // a duplicate node better not exist
            Debug.Assert(-1 == FindNodeOffset(node));

            XmlNode retNode = base.AddNode(node);
            Debug.Assert(retNode is XmlAttribute);
            return (XmlAttribute)retNode;
        }
    }

    // From XmlNodeList.cs
    // Represents an ordered collection of nodes.
    public abstract class XmlNodeList : IEnumerable, IDisposable
    {
        // Retrieves a node at the given index.
        public abstract XmlNode? Item(int index);

        // Gets the number of nodes in this XmlNodeList.
        public abstract int Count { get; }

        // Provides a simple ForEach-style iteration over the collection of nodes in
        // this XmlNodeList.
        public abstract IEnumerator GetEnumerator();

        // Retrieves a node at the given index.
        [System.Runtime.CompilerServices.IndexerName("ItemOf")]
        public virtual XmlNode? this[int i] { get { return Item(i); } }

        void IDisposable.Dispose()
        {
            PrivateDisposeNodeList();
        }

        protected virtual void PrivateDisposeNodeList() { }
    }

    // From XmlChildNodes.cs
    internal sealed class XmlChildNodes : XmlNodeList
    {
        private readonly XmlNode _container;

        public XmlChildNodes(XmlNode container)
        {
            _container = container;
        }

        public override XmlNode? Item(int i)
        {
            // Out of range indexes return a null XmlNode
            if (i < 0)
                return null;
            for (XmlNode? n = _container.FirstChild; n != null; n = n.NextSibling, i--)
            {
                if (i == 0)
                    return n;
            }
            return null;
        }

        public override int Count
        {
            get
            {
                int c = 0;
                for (XmlNode? n = _container.FirstChild; n != null; n = n.NextSibling)
                {
                    c++;
                }
                return c;
            }
        }

        public override IEnumerator GetEnumerator()
        {
            if (_container.FirstChild == null)
            {
                return new EmptyEnumerator();
            }
            else
            {
                return new XmlChildEnumerator(_container);
            }
        }
    }

    // From XmlChildEnumerator.cs
    internal sealed class XmlChildEnumerator : IEnumerator
    {
        internal XmlNode container;
        internal XmlNode? child;
        internal bool isFirst;

        internal XmlChildEnumerator(XmlNode container)
        {
            this.container = container;
            this.child = container.FirstChild;
            this.isFirst = true;
        }

        bool IEnumerator.MoveNext()
        {
            return this.MoveNext();
        }

        internal bool MoveNext()
        {
            if (isFirst)
            {
                child = container.FirstChild;
                isFirst = false;
            }
            else if (child != null)
            {
                child = child.NextSibling;
            }

            return child != null;
        }

        void IEnumerator.Reset()
        {
            isFirst = true;
            child = container.FirstChild;
        }

        object? IEnumerator.Current
        {
            get
            {
                return this.Current;
            }
        }

        internal XmlNode Current
        {
            get
            {
                if (isFirst || child == null)
                    throw new InvalidOperationException(SR.Xml_InvalidOperation);

                return child;
            }
        }
    }

    // From System/Xml/EmptyEnumerator.cs
    internal sealed class EmptyEnumerator : IEnumerator
    {
        bool IEnumerator.MoveNext()
        {
            return false;
        }

        void IEnumerator.Reset()
        {
        }

        object? IEnumerator.Current
        {
            get
            {
                throw new InvalidOperationException(SR.Xml_InvalidOperation);
            }
        }
    }

    // From XmlElementList.cs
    // .NET keeps it up to date with the document's NodeInserted and NodeRemoved
    // events; here the document calls ConcurrencyCheck where it would raise them
    // (XmlDocument.AfterChange).
    internal sealed class XmlElementList : XmlNodeList
    {
        private readonly string _asterisk = null!;
        private int _changeCount; //recording the total number that the dom tree has been changed ( insertion and deletion )
        // the member vars below are saved for further reconstruction
        private readonly string? _name;         //only one of 2 string groups will be initialized depends on which constructor is called.
        [ScopeSafe("the string kept is the name table's own entry, which lives as long as the name table (whose growth is listed under NameTable::Grow)", nameof(ConcurrencyCheck))]
        private string? _localName;
        [ScopeSafe("the string kept is the name table's own entry, which lives as long as the name table (whose growth is listed under NameTable::Grow)", nameof(ConcurrencyCheck))]
        private string? _namespaceURI;
        private readonly XmlNode _rootNode;
        // the member vars below are saved for future reconstruction
        private int _curInd;       // -1 means the starting point for a new search round
        [ScopeSafe("a cursor to a node that already exists in the document (GetNthMatchingNode/GetNextNode find nodes, they don't make them)", "Item")]
        private XmlNode _curElem;      // if sets to rootNode, means the starting point for a new search round
        private bool _empty;        // whether the list is empty
        private bool _atomized;     //whether the localname and namespaceuri are atomized
        private int _matchCount;   // cached list count. -1 means it needs reconstruction
        private XmlDocument? _listening;

        private XmlElementList(XmlNode parent)
        {
            Debug.Assert(parent != null);
            Debug.Assert(parent.NodeType == XmlNodeType.Element || parent.NodeType == XmlNodeType.Document);
            _rootNode = parent;
            Debug.Assert(parent.Document != null);
            _curInd = -1;
            _curElem = _rootNode;
            _changeCount = 0;
            _empty = false;
            _atomized = true;
            _matchCount = -1;
            _listening = parent.Document;
            _listening.AddElementList(this);
        }

        internal void ConcurrencyCheck(XmlNode node, bool inserted)
        {
            if (!_atomized)
            {
                XmlNameTable nameTable = _rootNode.Document.NameTable;
                _localName = nameTable.Add(_localName!);
                _namespaceURI = nameTable.Add(_namespaceURI!);
                _atomized = true;
            }
            if (IsMatch(node))
            {
                _changeCount++;
                _curInd = -1;
                _curElem = _rootNode;
                if (inserted)
                    _empty = false;
            }
            _matchCount = -1;
        }

        internal XmlElementList(XmlNode parent, string name) : this(parent)
        {
            Debug.Assert(parent.Document != null);
            XmlNameTable nt = parent.Document.NameTable;
            Debug.Assert(nt != null);
            _asterisk = nt.Add("*");
            _name = nt.Add(name);
            _localName = null;
            _namespaceURI = null;
        }

        internal XmlElementList(XmlNode parent, string localName, string namespaceURI) : this(parent)
        {
            Debug.Assert(parent.Document != null);
            XmlNameTable nt = parent.Document.NameTable;
            Debug.Assert(nt != null);
            _asterisk = nt.Add("*");
            _localName = nt.Get(localName);
            _namespaceURI = nt.Get(namespaceURI);
            if ((_localName == null) || (_namespaceURI == null))
            {
                _empty = true;
                _atomized = false;
                _localName = localName;
                _namespaceURI = namespaceURI;
            }
            _name = null;
        }

        internal int ChangeCount
        {
            get { return _changeCount; }
        }

        // return the next element node that is in PreOrder
        private XmlNode? NextElemInPreOrder(XmlNode curNode)
        {
            Debug.Assert(curNode != null);
            //For preorder walking, first try its child
            XmlNode? retNode = curNode.FirstChild;
            if (retNode == null)
            {
                //if no child, the next node forward will the be the NextSibling of the first ancestor which has NextSibling
                //so, first while-loop find out such an ancestor (until no more ancestor or the ancestor is the rootNode
                retNode = curNode;
                while (retNode != null
                        && retNode != _rootNode
                        && retNode.NextSibling == null)
                {
                    retNode = retNode.ParentNode;
                }
                //then if such ancestor exists, set the retNode to its NextSibling
                if (retNode != null && retNode != _rootNode)
                    retNode = retNode.NextSibling;
            }
            if (retNode == _rootNode)
                //if reach the rootNode, consider having walked through the whole tree and no more element after the curNode
                retNode = null;
            return retNode;
        }

        // return the previous element node that is in PreOrder
        private XmlNode? PrevElemInPreOrder(XmlNode curNode)
        {
            Debug.Assert(curNode != null);
            //For preorder walking, the previous node will be the right-most node in the tree of PreviousSibling of the curNode
            XmlNode? retNode = curNode.PreviousSibling;
            // so if the PreviousSibling is not null, going through the tree down to find the right-most node
            while (retNode != null)
            {
                if (retNode.LastChild == null)
                    break;
                retNode = retNode.LastChild;
            }
            // if no PreviousSibling, the previous node will be the curNode's parentNode
            retNode ??= curNode.ParentNode;
            // if the final retNode is rootNode, consider having walked through the tree and no more previous node
            if (retNode == _rootNode)
                retNode = null;
            return retNode;
        }

        // if the current node a matching element node
        private bool IsMatch(XmlNode curNode)
        {
            if (curNode.NodeType == XmlNodeType.Element)
            {
                if (_name != null)
                {
                    if (Ref.Equal(_name, _asterisk) || Ref.Equal(curNode.Name, _name))
                        return true;
                }
                else
                {
                    if (
                        (Ref.Equal(_localName, _asterisk) || Ref.Equal(curNode.LocalName, _localName)) &&
                        (Ref.Equal(_namespaceURI, _asterisk) || curNode.NamespaceURI == _namespaceURI)
                    )
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private XmlNode? GetMatchingNode(XmlNode n, bool bNext)
        {
            Debug.Assert(n != null);
            XmlNode? node = n;
            do
            {
                if (bNext)
                    node = NextElemInPreOrder(node);
                else
                    node = PrevElemInPreOrder(node);
            } while (node != null && !IsMatch(node));
            return node;
        }

        private XmlNode? GetNthMatchingNode(XmlNode n, bool bNext, int nCount)
        {
            Debug.Assert(n != null);
            XmlNode? node = n;
            for (int ind = 0; ind < nCount; ind++)
            {
                node = GetMatchingNode(node, bNext);
                if (node == null)
                    return null;
            }
            return node;
        }

        //the function is for the enumerator to find out the next available matching element node
        public XmlNode? GetNextNode(XmlNode? n)
        {
            if (_empty)
                return null;
            XmlNode node = n ?? _rootNode;
            return GetMatchingNode(node, true);
        }

        public override XmlNode? Item(int index)
        {
            if (_rootNode == null || index < 0)
                return null;

            if (_empty)
                return null;
            if (_curInd == index)
                return _curElem;
            int nDiff = index - _curInd;
            bool bForward = (nDiff > 0);
            if (nDiff < 0)
                nDiff = -nDiff;
            XmlNode? node;
            if ((node = GetNthMatchingNode(_curElem, bForward, nDiff)) != null)
            {
                _curInd = index;
                _curElem = node;
                return _curElem;
            }
            return null;
        }

        public override int Count
        {
            get
            {
                if (_empty)
                    return 0;
                if (_matchCount < 0)
                {
                    int currMatchCount = 0;
                    int currChangeCount = _changeCount;
                    XmlNode? node = _rootNode;
                    while ((node = GetMatchingNode(node, true)) != null)
                    {
                        currMatchCount++;
                    }
                    if (currChangeCount != _changeCount)
                    {
                        return currMatchCount;
                    }
                    _matchCount = currMatchCount;
                }
                return _matchCount;
            }
        }

        public override IEnumerator GetEnumerator()
        {
            if (_empty)
                return new XmlEmptyElementListEnumerator();
            return new XmlElementListEnumerator(this);
        }

        protected override void PrivateDisposeNodeList()
        {
            if (_listening != null)
            {
                _listening.RemoveElementList(this);
                _listening = null;
            }
        }
    }

    internal sealed class XmlElementListEnumerator : IEnumerator
    {
        private readonly XmlElementList _list;
        [ScopeSafe("a cursor to a node that already exists in the document (GetNthMatchingNode/GetNextNode find nodes, they don't make them)", nameof(MoveNext))]
        private XmlNode? _curElem;
        private int _changeCount; //save the total number that the dom tree has been changed ( insertion and deletion ) when this enumerator is created

        public XmlElementListEnumerator(XmlElementList list)
        {
            _list = list;
            _curElem = null;
            _changeCount = list.ChangeCount;
        }

        public bool MoveNext()
        {
            if (_list.ChangeCount != _changeCount)
            {
                //the number mismatch, there is new change(s) happened since last MoveNext() is called.
                throw new InvalidOperationException(DomSR.Xdom_Enum_ElementList);
            }
            else
            {
                _curElem = _list.GetNextNode(_curElem);
            }
            return _curElem != null;
        }

        public void Reset()
        {
            _curElem = null;
            //reset the number of changes to be synced with current dom tree as well
            _changeCount = _list.ChangeCount;
        }

        public object? Current
        {
            get { return _curElem; }
        }
    }

    internal sealed class XmlEmptyElementListEnumerator : IEnumerator
    {
        public XmlEmptyElementListEnumerator()
        {
        }

        public bool MoveNext()
        {
            return false;
        }

        public void Reset()
        {
        }

        public object? Current
        {
            get { return null; }
        }
    }

    // From XmlImplementation.cs
    // Provides methods for performing operations that are independent of any
    // particular instance of the document object model.
    public class XmlImplementation
    {
        private readonly XmlNameTable _nameTable;

        // Initializes a new instance of the XmlImplementation class.
        public XmlImplementation() : this(new NameTable())
        {
        }

        public XmlImplementation(XmlNameTable nt)
        {
            _nameTable = nt;
        }

        // Test if the DOM implementation implements a specific feature.
        public bool HasFeature(string strFeature, string strVersion)
        {
            if (string.Equals("XML", strFeature, StringComparison.OrdinalIgnoreCase))
            {
                if (strVersion == null || strVersion == "1.0" || strVersion == "2.0")
                    return true;
            }
            return false;
        }

        // Creates a new XmlDocument.
        public virtual XmlDocument CreateDocument()
        {
            return new XmlDocument(this);
        }

        internal XmlNameTable NameTable
        {
            get { return _nameTable; }
        }
    }

    // From XmlName.cs (without IXmlSchemaInfo, which zero mode doesn't have)
    internal sealed class XmlName
    {
        private readonly string _prefix;
        private readonly string _localName;
        private readonly string _ns;
        [ScopeSafe("the string kept is the name table's own entry, which lives as long as the name table (whose growth is listed under NameTable::Grow)", nameof(Name))]
        private string? _name;
        private readonly int _hashCode;
        internal XmlDocument ownerDoc;
        internal XmlName next;

        internal XmlName(string prefix, string localName, string ns, int hashCode, XmlDocument ownerDoc, XmlName next)
        {
            _prefix = prefix;
            _localName = localName;
            _ns = ns;
            _name = null;
            _hashCode = hashCode;
            this.ownerDoc = ownerDoc;
            this.next = next;
        }

        public string LocalName
        {
            get
            {
                return _localName;
            }
        }

        public string NamespaceURI
        {
            get
            {
                return _ns;
            }
        }

        public string Prefix
        {
            get
            {
                return _prefix;
            }
        }

        public int HashCode
        {
            get
            {
                return _hashCode;
            }
        }

        public XmlDocument OwnerDocument
        {
            get
            {
                return ownerDoc;
            }
        }

        public string Name
        {
            get
            {
                if (_name == null)
                {
                    Debug.Assert(_prefix != null);
                    if (_prefix.Length > 0)
                    {
                        if (_localName.Length > 0)
                        {
                            string n = _prefix + ":" + _localName;
                            _name ??= ownerDoc.NameTable.Add(n);
                        }
                        else
                        {
                            _name = _prefix;
                        }
                    }
                    else
                    {
                        _name = _localName;
                    }
                }
                return _name;
            }
        }

        // .NET hashes with string.GetHashCode (randomized); nothing depends
        // on the value but that the same name hashes the same.
        public static int GetHashCode(string name)
        {
            int hashCode = 0;
            if (name != null)
            {
                return NameTable.ComputeHash(name.AsSpan(name.LastIndexOf(':') + 1));
            }
            return hashCode;
        }
    }

    // From DomNameTable.cs
    internal sealed class DomNameTable
    {
        private XmlName[] _entries;
        private int _count;
        private int _mask;
        private readonly XmlDocument _ownerDocument;
        private readonly XmlNameTable _nameTable;

        private const int InitialSize = 64; // must be a power of two

        public DomNameTable(XmlDocument document)
        {
            _ownerDocument = document;
            _nameTable = document.NameTable;
            _entries = new XmlName[InitialSize];
            _mask = InitialSize - 1;
            Debug.Assert((_entries.Length & _mask) == 0);  // entries.Length must be a power of two
        }

        public XmlName? GetName(string? prefix, string localName, string? ns)
        {
            prefix ??= "";
            ns ??= "";

            int hashCode = XmlName.GetHashCode(localName);

            for (XmlName e = _entries[hashCode & _mask]; e != null; e = e.next)
            {
                if (e.HashCode == hashCode
                    && ((object)e.LocalName == (object)localName
                        || e.LocalName.Equals(localName))
                    && ((object)e.Prefix == (object)prefix
                        || e.Prefix.Equals(prefix))
                    && ((object)e.NamespaceURI == (object)ns
                        || e.NamespaceURI.Equals(ns)))
                {
                    return e;
                }
            }
            return null;
        }

        public XmlName AddName(string? prefix, string localName, string? ns)
        {
            prefix ??= "";
            ns ??= "";

            int hashCode = XmlName.GetHashCode(localName);

            for (XmlName e = _entries[hashCode & _mask]; e != null; e = e.next)
            {
                if (e.HashCode == hashCode
                    && ((object)e.LocalName == (object)localName
                        || e.LocalName.Equals(localName))
                    && ((object)e.Prefix == (object)prefix
                        || e.Prefix.Equals(prefix))
                    && ((object)e.NamespaceURI == (object)ns
                        || e.NamespaceURI.Equals(ns)))
                {
                    return e;
                }
            }

            prefix = _nameTable.Add(prefix);
            localName = _nameTable.Add(localName);
            ns = _nameTable.Add(ns);
            int index = hashCode & _mask;
            XmlName name = new XmlName(prefix, localName, ns, hashCode, _ownerDocument, _entries[index]);
            _entries[index] = name;

            if (_count++ == _mask)
            {
                Grow();
            }

            return name;
        }

        private void Grow()
        {
            int newMask = _mask * 2 + 1;
            XmlName[] oldEntries = _entries;
            XmlName[] newEntries = new XmlName[newMask + 1];

            // use oldEntries.Length to eliminate the range check
            for (int i = 0; i < oldEntries.Length; i++)
            {
                XmlName name = oldEntries[i];
                while (name != null)
                {
                    int newIndex = name.HashCode & newMask;
                    XmlName tmp = name.next;
                    name.next = newEntries[newIndex];
                    newEntries[newIndex] = name;
                    name = tmp;
                }
            }
            _entries = newEntries;
            _mask = newMask;
        }
    }

    // From XmlDomTextWriter.cs
    // Represents a writer that will make it possible to work with prefixes even
    // if the namespace is not specified.
    // This is not possible with XmlTextWriter. But this class inherits XmlTextWriter.
    internal sealed class XmlDOMTextWriter : XmlTextWriter
    {
        public XmlDOMTextWriter(Stream w, Encoding? encoding) : base(w, encoding)
        {
        }

        public XmlDOMTextWriter(TextWriter w) : base(w)
        {
        }

        // Overrides the baseclass implementation so that emptystring prefixes do
        // do not fail if namespace is not specified.
        public override void WriteStartElement(string? prefix, string localName, string? ns)
        {
            if (string.IsNullOrEmpty(ns) && !string.IsNullOrEmpty(prefix))
                prefix = "";

            base.WriteStartElement(prefix, localName, ns);
        }

        // Overrides the baseclass implementation so that emptystring prefixes do
        // do not fail if namespace is not specified.
        public override void WriteStartAttribute(string? prefix, string localName, string? ns)
        {
            if (string.IsNullOrEmpty(ns) && !string.IsNullOrEmpty(prefix))
                prefix = "";

            base.WriteStartAttribute(prefix, localName, ns);
        }
    }

    // From XmlDocument.cs
    // Represents an entire document. An XmlDocument contains XML data.
    public class XmlDocument : XmlNode
    {
        private const string DocumentName = "#document";
        private const string DocumentFragmentName = "#document-fragment";
        private const string CommentName = "#comment";
        private const string TextName = "#text";
        private const string CDataSectionName = "#cdata-section";
        private const string EntityName = "#entity";
        private const string ID = "id";
        private const string Xmlns = "xmlns";
        private const string Xml = "xml";
        private const string Space = "space";
        private const string Lang = "lang";
        private const string NonSignificantWhitespaceName = "#whitespace";
        private const string SignificantWhitespaceName = "#significant-whitespace";

        private readonly XmlImplementation _implementation;
        private readonly DomNameTable _domNameTable; // hash table of XmlName
        private XmlLinkedNode? _lastChild;
        private bool _actualLoadingStatus;

        // The lists GetElementsByTagName made, which .NET's NodeInserted and
        // NodeRemoved events would keep up to date (see XmlElementList).
        private List<XmlElementList>? _elementLists;

        internal bool fEntRefNodesPresent;
        internal bool fCDataNodesPresent;

        private bool _preserveWhitespace;
        private bool _isLoading;

        // special name strings for
        internal string strDocumentName;
        internal string strDocumentFragmentName;
        internal string strCommentName;
        internal string strTextName;
        internal string strCDataSectionName;
        internal string strEntityName;
        internal string strID;
        internal string strXmlns;
        internal string strXml;
        internal string strSpace;
        internal string strLang;

        internal string strNonSignificantWhitespaceName;
        internal string strSignificantWhitespaceName;
        internal string strReservedXmlns;
        internal string strReservedXml;

        internal string baseURI;

        public XmlDocument() : this(new XmlImplementation())
        {
        }

        public XmlDocument(XmlNameTable nt) : this(new XmlImplementation(nt))
        {
        }

        // .NET seeds a NameTable with precomputed hashes (a static table
        // made at startup, which zero mode avoids): Add gives the same strings.
        protected internal XmlDocument(XmlImplementation imp) : base()
        {
            _implementation = imp;
            _domNameTable = new DomNameTable(this);

            baseURI = "";

            XmlNameTable customNameTable = imp.NameTable;
            strDocumentName = customNameTable.Add(DocumentName);
            strDocumentFragmentName = customNameTable.Add(DocumentFragmentName);
            strCommentName = customNameTable.Add(CommentName);
            strTextName = customNameTable.Add(TextName);
            strCDataSectionName = customNameTable.Add(CDataSectionName);
            strEntityName = customNameTable.Add(EntityName);
            strID = customNameTable.Add(ID);
            strNonSignificantWhitespaceName = customNameTable.Add(NonSignificantWhitespaceName);
            strSignificantWhitespaceName = customNameTable.Add(SignificantWhitespaceName);
            strXmlns = customNameTable.Add(Xmlns);
            strXml = customNameTable.Add(Xml);
            strSpace = customNameTable.Add(Space);
            strLang = customNameTable.Add(Lang);
            strReservedXmlns = customNameTable.Add(XmlReservedNs.NsXmlNs);
            strReservedXml = customNameTable.Add(XmlReservedNs.NsXml);
        }

        internal static void CheckName(string name)
        {
            int endPos = ValidateNames.ParseNmtoken(name, 0);
            if (endPos < name.Length)
            {
                throw new XmlException(SR.Xml_BadNameChar, XmlException.BuildCharExceptionArgs(name, endPos));
            }
        }

        internal XmlName AddXmlName(string? prefix, string localName, string? namespaceURI)
        {
            XmlName n = _domNameTable.AddName(prefix, localName, namespaceURI);
            Debug.Assert((prefix == null) ? (n.Prefix.Length == 0) : (prefix == n.Prefix));
            Debug.Assert(n.LocalName == localName);
            Debug.Assert((namespaceURI == null) ? (n.NamespaceURI.Length == 0) : (n.NamespaceURI == namespaceURI));
            return n;
        }

        internal XmlName? GetXmlName(string? prefix, string localName, string? namespaceURI)
        {
            XmlName? n = _domNameTable.GetName(prefix, localName, namespaceURI);
            return n;
        }

        internal XmlName AddAttrXmlName(string? prefix, string localName, string? namespaceURI)
        {
            XmlName xmlName = AddXmlName(prefix, localName, namespaceURI);
            Debug.Assert((prefix == null) ? (xmlName.Prefix.Length == 0) : (prefix == xmlName.Prefix));
            Debug.Assert(xmlName.LocalName == localName);
            Debug.Assert((namespaceURI == null) ? (xmlName.NamespaceURI.Length == 0) : (xmlName.NamespaceURI == namespaceURI));

            if (!this.IsLoading)
            {
                // Use atomized versions instead of prefix, localName and nsURI
                object oPrefix = xmlName.Prefix;
                object oNamespaceURI = xmlName.NamespaceURI;
                object oLocalName = xmlName.LocalName;
                if ((oPrefix == (object)strXmlns || (xmlName.Prefix.Length == 0 && oLocalName == (object)strXmlns)) ^ (oNamespaceURI == (object)strReservedXmlns))
                    throw new ArgumentException(SR.Format(DomSR.Xdom_Attr_Reserved_XmlNS, namespaceURI));
            }
            return xmlName;
        }

        // Creates a duplicate of this node.
        public override XmlNode CloneNode(bool deep)
        {
            XmlDocument clone = Implementation.CreateDocument();
            clone.SetBaseURI(this.baseURI);
            if (deep)
                clone.ImportChildren(this, clone, deep);

            return clone;
        }

        // Gets the type of the current node.
        public override XmlNodeType NodeType
        {
            get { return XmlNodeType.Document; }
        }

        public override XmlNode? ParentNode
        {
            get { return null; }
        }

        // Gets the node for the DOCTYPE declaration.
        public virtual XmlDocumentType? DocumentType
        {
            get { return (XmlDocumentType?)FindChild(XmlNodeType.DocumentType); }
        }

        internal virtual XmlDeclaration? Declaration
        {
            get
            {
                if (HasChildNodes)
                {
                    XmlDeclaration? dec = FirstChild as XmlDeclaration;
                    return dec;
                }
                return null;
            }
        }

        // Gets the XmlImplementation object for this document.
        public XmlImplementation Implementation
        {
            get { return _implementation; }
        }

        // Gets the name of the node.
        public override string Name
        {
            get { return strDocumentName; }
        }

        // Gets the name of the current node without the namespace prefix.
        public override string LocalName
        {
            get { return strDocumentName; }
        }

        // Gets the root XmlElement for the document.
        public XmlElement? DocumentElement
        {
            get { return (XmlElement?)FindChild(XmlNodeType.Element); }
        }

        internal override bool IsContainer
        {
            get { return true; }
        }

        internal override XmlLinkedNode? LastNode
        {
            get { return _lastChild; }
            set { _lastChild = value; }
        }

        // Gets the XmlDocument that contains this node.
        public override XmlDocument? OwnerDocument
        {
            get { return null; }
        }

        internal override bool IsValidChildType(XmlNodeType type)
        {
            switch (type)
            {
                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.Comment:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    return true;

                case XmlNodeType.DocumentType:
                    if (DocumentType != null)
                        throw new InvalidOperationException(DomSR.Xdom_DualDocumentTypeNode);
                    return true;

                case XmlNodeType.Element:
                    if (DocumentElement != null)
                        throw new InvalidOperationException(DomSR.Xdom_DualDocumentElementNode);
                    return true;

                case XmlNodeType.XmlDeclaration:
                    if (Declaration != null)
                        throw new InvalidOperationException(DomSR.Xdom_DualDeclarationNode);
                    return true;

                default:
                    return false;
            }
        }

        // the function examines all the siblings before the refNode
        //  if any of the nodes has type equals to "nt", return true; otherwise, return false;
        private static bool HasNodeTypeInPrevSiblings(XmlNodeType nt, XmlNode? refNode)
        {
            if (refNode == null)
                return false;

            XmlNode? node = null;
            if (refNode.ParentNode != null)
                node = refNode.ParentNode.FirstChild;
            while (node != null)
            {
                if (node.NodeType == nt)
                    return true;
                if (node == refNode)
                    break;
                node = node.NextSibling;
            }
            return false;
        }

        // the function examines all the siblings after the refNode
        //  if any of the nodes has the type equals to "nt", return true; otherwise, return false;
        private static bool HasNodeTypeInNextSiblings(XmlNodeType nt, XmlNode? refNode)
        {
            XmlNode? node = refNode;
            while (node != null)
            {
                if (node.NodeType == nt)
                    return true;
                node = node.NextSibling;
            }
            return false;
        }

        internal override bool CanInsertBefore(XmlNode newChild, XmlNode? refChild)
        {
            refChild ??= FirstChild;

            if (refChild == null)
                return true;

            switch (newChild.NodeType)
            {
                case XmlNodeType.XmlDeclaration:
                    return (refChild == FirstChild);

                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.Comment:
                    return refChild.NodeType != XmlNodeType.XmlDeclaration;

                case XmlNodeType.DocumentType:
                    {
                        if (refChild.NodeType != XmlNodeType.XmlDeclaration)
                        {
                            //if refChild is not the XmlDeclaration node, only need to go through the sibling before and including refChild to
                            //  make sure no Element ( rootElem node ) before the current position
                            return !HasNodeTypeInPrevSiblings(XmlNodeType.Element, refChild.PreviousSibling);
                        }
                    }
                    break;

                case XmlNodeType.Element:
                    {
                        if (refChild.NodeType != XmlNodeType.XmlDeclaration)
                        {
                            //if refChild is not the XmlDeclaration node, only need to go through the siblings after and including the refChild to
                            //  make sure no DocType node and XmlDeclaration node after the current position.
                            return !HasNodeTypeInNextSiblings(XmlNodeType.DocumentType, refChild);
                        }
                    }
                    break;
            }

            return false;
        }

        internal override bool CanInsertAfter(XmlNode newChild, XmlNode? refChild)
        {
            refChild ??= LastChild;

            if (refChild == null)
                return true;

            switch (newChild.NodeType)
            {
                case XmlNodeType.ProcessingInstruction:
                case XmlNodeType.Comment:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    return true;

                case XmlNodeType.DocumentType:
                    {
                        //we will have to go through all the siblings before the refChild just to make sure no Element node ( rootElem )
                        //  before the current position
                        return !HasNodeTypeInPrevSiblings(XmlNodeType.Element, refChild);
                    }

                case XmlNodeType.Element:
                    {
                        return !HasNodeTypeInNextSiblings(XmlNodeType.DocumentType, refChild.NextSibling);
                    }
            }

            return false;
        }

        // Creates an XmlAttribute with the specified name.
        public XmlAttribute CreateAttribute(string name)
        {
            string prefix;
            string localName;
            string namespaceURI = "";

            SplitName(name, out prefix, out localName);

            SetDefaultNamespace(prefix, localName, ref namespaceURI);

            return CreateAttribute(prefix, localName, namespaceURI);
        }

        internal void SetDefaultNamespace(string prefix, string localName, ref string namespaceURI)
        {
            if (prefix == strXmlns || (prefix.Length == 0 && localName == strXmlns))
            {
                namespaceURI = strReservedXmlns;
            }
            else if (prefix == strXml)
            {
                namespaceURI = strReservedXml;
            }
        }

        // Creates a XmlCDataSection containing the specified data.
        public virtual XmlCDataSection CreateCDataSection(string? data)
        {
            fCDataNodesPresent = true;
            return new XmlCDataSection(data, this);
        }

        // Creates an XmlComment containing the specified data.
        public virtual XmlComment CreateComment(string? data)
        {
            return new XmlComment(data, this);
        }

        // Returns a new XmlDocumentType object.
        public virtual XmlDocumentType CreateDocumentType(string name, string? publicId, string? systemId, string? internalSubset)
        {
            return new XmlDocumentType(name, publicId, systemId, internalSubset, this);
        }

        // Creates an XmlDocumentFragment.
        public virtual XmlDocumentFragment CreateDocumentFragment()
        {
            return new XmlDocumentFragment(this);
        }

        // Creates an element with the specified name.
        public XmlElement CreateElement(string name)
        {
            string prefix;
            string localName;
            SplitName(name, out prefix, out localName);
            return CreateElement(prefix, localName, "");
        }

        // Creates an XmlEntityReference with the specified name.
        public virtual XmlEntityReference CreateEntityReference(string name)
        {
            return new XmlEntityReference(name, this);
        }

        // Creates a XmlProcessingInstruction with the specified name
        // and data strings.
        public virtual XmlProcessingInstruction CreateProcessingInstruction(string target, string? data)
        {
            ArgumentNullException.ThrowIfNull(target);
            return new XmlProcessingInstruction(target, data, this);
        }

        // Creates a XmlDeclaration node with the specified values.
        public virtual XmlDeclaration CreateXmlDeclaration(string version, string? encoding, string? standalone)
        {
            return new XmlDeclaration(version, encoding, standalone, this);
        }

        // Creates an XmlText with the specified text.
        public virtual XmlText CreateTextNode(string? text)
        {
            return new XmlText(text, this);
        }

        // Creates a XmlSignificantWhitespace node.
        public virtual XmlSignificantWhitespace CreateSignificantWhitespace(string? text)
        {
            return new XmlSignificantWhitespace(text, this);
        }

        // Creates a XmlWhitespace node.
        public virtual XmlWhitespace CreateWhitespace(string? text)
        {
            return new XmlWhitespace(text, this);
        }

        // Returns an XmlNodeList containing
        // a list of all descendant elements that match the specified name.
        public virtual XmlNodeList GetElementsByTagName(string name)
        {
            return new XmlElementList(this, name);
        }

        // DOM Level 2

        // Creates an XmlAttribute with the specified LocalName
        // and NamespaceURI.
        public XmlAttribute CreateAttribute(string qualifiedName, string? namespaceURI)
        {
            string prefix;
            string localName;

            SplitName(qualifiedName, out prefix, out localName);
            return CreateAttribute(prefix, localName, namespaceURI);
        }

        // Creates an XmlElement with the specified LocalName and
        // NamespaceURI.
        public XmlElement CreateElement(string qualifiedName, string? namespaceURI)
        {
            string prefix;
            string localName;
            SplitName(qualifiedName, out prefix, out localName);
            return CreateElement(prefix, localName, namespaceURI);
        }

        // Returns a XmlNodeList containing
        // a list of all descendant elements that match the specified name.
        public virtual XmlNodeList GetElementsByTagName(string localName, string namespaceURI)
        {
            return new XmlElementList(this, localName, namespaceURI);
        }

        // Returns the XmlElement with the specified ID: none without a DTD
        // (see the header).
        public virtual XmlElement? GetElementById(string elementId)
        {
            return null;
        }

        // Imports a node from another document to this document.
        public virtual XmlNode ImportNode(XmlNode node, bool deep)
        {
            return ImportNodeInternal(node, deep);
        }

        private XmlNode ImportNodeInternal(XmlNode node, bool deep)
        {
            if (node == null)
            {
                throw new InvalidOperationException(DomSR.Xdom_Import_NullNode);
            }
            else
            {
                XmlNode newNode;
                switch (node.NodeType)
                {
                    case XmlNodeType.Element:
                        newNode = CreateElement(node.Prefix, node.LocalName, node.NamespaceURI);
                        ImportAttributes(node, newNode);
                        if (deep)
                            ImportChildren(node, newNode, deep);
                        break;

                    case XmlNodeType.Attribute:
                        Debug.Assert(((XmlAttribute)node).Specified);
                        newNode = CreateAttribute(node.Prefix, node.LocalName, node.NamespaceURI);
                        ImportChildren(node, newNode, true);
                        break;

                    case XmlNodeType.Text:
                        newNode = CreateTextNode(node.Value);
                        break;
                    case XmlNodeType.Comment:
                        newNode = CreateComment(node.Value);
                        break;
                    case XmlNodeType.ProcessingInstruction:
                        newNode = CreateProcessingInstruction(node.Name, node.Value!);
                        break;
                    case XmlNodeType.XmlDeclaration:
                        XmlDeclaration decl = (XmlDeclaration)node;
                        newNode = CreateXmlDeclaration(decl.Version, decl.Encoding, decl.Standalone);
                        break;
                    case XmlNodeType.CDATA:
                        newNode = CreateCDataSection(node.Value);
                        break;
                    case XmlNodeType.DocumentType:
                        XmlDocumentType docType = (XmlDocumentType)node;
                        newNode = CreateDocumentType(docType.Name, docType.PublicId, docType.SystemId, docType.InternalSubset);
                        break;
                    case XmlNodeType.DocumentFragment:
                        newNode = CreateDocumentFragment();
                        if (deep)
                            ImportChildren(node, newNode, deep);
                        break;

                    case XmlNodeType.EntityReference:
                        newNode = CreateEntityReference(node.Name);
                        // we don't import the children of entity reference because they might result in different
                        // children nodes given different namespace context in the new document.
                        break;

                    case XmlNodeType.Whitespace:
                        newNode = CreateWhitespace(node.Value);
                        break;

                    case XmlNodeType.SignificantWhitespace:
                        newNode = CreateSignificantWhitespace(node.Value);
                        break;

                    default:
                        throw new InvalidOperationException(SR.Format(DomSR.Xdom_Import, XmlReader.NodeTypeName(node.NodeType)));
                }

                return newNode;
            }
        }

        private void ImportAttributes(XmlNode fromElem, XmlNode toElem)
        {
            int cAttr = fromElem.Attributes!.Count;
            for (int iAttr = 0; iAttr < cAttr; iAttr++)
            {
                if (fromElem.Attributes[iAttr].Specified)
                    toElem.Attributes!.SetNamedItem(ImportNodeInternal(fromElem.Attributes[iAttr], true));
            }
        }

        private void ImportChildren(XmlNode fromNode, XmlNode toNode, bool deep)
        {
            Debug.Assert(toNode.NodeType != XmlNodeType.EntityReference);
            for (XmlNode? n = fromNode.FirstChild; n != null; n = n.NextSibling)
            {
                toNode.AppendChild(ImportNodeInternal(n, deep));
            }
        }

        // Microsoft extensions

        // Gets the XmlNameTable associated with this implementation.
        public XmlNameTable NameTable
        {
            get { return _implementation.NameTable; }
        }

        // Creates a XmlAttribute with the specified Prefix, LocalName,
        // and NamespaceURI.
        public virtual XmlAttribute CreateAttribute(string? prefix, string localName, string? namespaceURI)
        {
            return new XmlAttribute(AddAttrXmlName(prefix, localName, namespaceURI), this);
        }

        // Creates an XmlElement with the specified Prefix, LocalName,
        // and NamespaceURI.
        public virtual XmlElement CreateElement(string? prefix, string localName, string? namespaceURI)
        {
            XmlElement elem = new XmlElement(AddXmlName(prefix, localName, namespaceURI), true, this);
            return elem;
        }

        // Gets or sets a value indicating whether to preserve whitespace.
        public bool PreserveWhitespace
        {
            get { return _preserveWhitespace; }
            set { _preserveWhitespace = value; }
        }

        // Gets a value indicating whether the node is read-only.
        public override bool IsReadOnly
        {
            get { return false; }
        }

        internal bool IsLoading
        {
            get { return _isLoading; }
            set { _isLoading = value; }
        }

        internal bool ActualLoadingStatus
        {
            get { return _actualLoadingStatus; }
            set { _actualLoadingStatus = value; }
        }

        // Creates a XmlNode with the specified XmlNodeType, Prefix, Name, and NamespaceURI.
        public virtual XmlNode CreateNode(XmlNodeType type, string? prefix, string name, string? namespaceURI)
        {
            switch (type)
            {
                case XmlNodeType.Element:
                    if (prefix != null)
                        return CreateElement(prefix, name, namespaceURI);
                    else
                        return CreateElement(name, namespaceURI);

                case XmlNodeType.Attribute:
                    if (prefix != null)
                        return CreateAttribute(prefix, name, namespaceURI);
                    else
                        return CreateAttribute(name, namespaceURI);

                case XmlNodeType.Text:
                    return CreateTextNode("");

                case XmlNodeType.CDATA:
                    return CreateCDataSection("");

                case XmlNodeType.EntityReference:
                    return CreateEntityReference(name);

                case XmlNodeType.ProcessingInstruction:
                    return CreateProcessingInstruction(name, "");

                case XmlNodeType.XmlDeclaration:
                    return CreateXmlDeclaration("1.0", null, null);

                case XmlNodeType.Comment:
                    return CreateComment("");

                case XmlNodeType.DocumentFragment:
                    return CreateDocumentFragment();

                case XmlNodeType.DocumentType:
                    return CreateDocumentType(name, "", "", "");

                case XmlNodeType.Document:
                    return new XmlDocument();

                case XmlNodeType.SignificantWhitespace:
                    return CreateSignificantWhitespace("");

                case XmlNodeType.Whitespace:
                    return CreateWhitespace("");

                default:
                    throw new ArgumentException(SR.Format(DomSR.Arg_CannotCreateNode, XmlReader.NodeTypeName(type)));
            }
        }

        // Creates an XmlNode with the specified node type, Name, and
        // NamespaceURI.
        public virtual XmlNode CreateNode(string nodeTypeString, string name, string? namespaceURI)
        {
            return CreateNode(ConvertToNodeType(nodeTypeString), name, namespaceURI);
        }

        // Creates an XmlNode with the specified XmlNodeType, Name, and
        // NamespaceURI.
        public virtual XmlNode CreateNode(XmlNodeType type, string name, string? namespaceURI)
        {
            return CreateNode(type, null, name, namespaceURI);
        }

        // Creates an XmlNode object based on the information in the XmlReader.
        // The reader must be positioned on a node or attribute.
        public virtual XmlNode? ReadNode(XmlReader reader)
        {
            ReadNodeState state;
            state.Document = this;
            state.Reader = reader;
            state.Node = null;
            IsLoading = true;
            // .NET resets IsLoading in a finally block, which a throw caught
            // by zero mode's Catch.Run jumps over
            Exception error = Catch.Run(ref state, s_readNode);
            IsLoading = false;
            if (error != null)
                throw error;
            return state.Node;
        }

        // A static readonly delegate, made at build time (a lambda's would be
        // cached on first use, which scripts/static-stores refuses).
        private static readonly CatchAction<ReadNodeState> s_readNode = static (ref ReadNodeState s) =>
        {
            XmlLoader loader = new XmlLoader();
            s.Node = loader.ReadCurrentNode(s.Document, s.Reader);
        };

        private struct ReadNodeState
        {
            public XmlDocument Document;
            public XmlReader Reader;
            public XmlNode? Node;
        }

        internal static XmlNodeType ConvertToNodeType(string nodeTypeString)
        {
            if (nodeTypeString == "element")
            {
                return XmlNodeType.Element;
            }
            else if (nodeTypeString == "attribute")
            {
                return XmlNodeType.Attribute;
            }
            else if (nodeTypeString == "text")
            {
                return XmlNodeType.Text;
            }
            else if (nodeTypeString == "cdatasection")
            {
                return XmlNodeType.CDATA;
            }
            else if (nodeTypeString == "entityreference")
            {
                return XmlNodeType.EntityReference;
            }
            else if (nodeTypeString == "entity")
            {
                return XmlNodeType.Entity;
            }
            else if (nodeTypeString == "processinginstruction")
            {
                return XmlNodeType.ProcessingInstruction;
            }
            else if (nodeTypeString == "comment")
            {
                return XmlNodeType.Comment;
            }
            else if (nodeTypeString == "document")
            {
                return XmlNodeType.Document;
            }
            else if (nodeTypeString == "documenttype")
            {
                return XmlNodeType.DocumentType;
            }
            else if (nodeTypeString == "documentfragment")
            {
                return XmlNodeType.DocumentFragment;
            }
            else if (nodeTypeString == "notation")
            {
                return XmlNodeType.Notation;
            }
            else if (nodeTypeString == "significantwhitespace")
            {
                return XmlNodeType.SignificantWhitespace;
            }
            else if (nodeTypeString == "whitespace")
            {
                return XmlNodeType.Whitespace;
            }
            throw new ArgumentException(SR.Format(DomSR.Xdom_Invalid_NT_String, nodeTypeString));
        }

        // Loads the XML document from the specified stream.
        public virtual void Load(Stream inStream)
        {
            // new XmlTextReader(inStream, NameTable), as SetupReader sets it up
            XmlTextReaderImpl reader = new XmlTextReaderImpl(inStream, NameTable);
            Load(reader);
            reader.Close(false);
        }

        // Loads the XML document from the specified TextReader.
        public virtual void Load(TextReader txtReader)
        {
            XmlTextReaderImpl reader = new XmlTextReaderImpl(txtReader, NameTable);
            Load(reader);
            reader.Close(false);
        }

        // Loads the XML document from the specified XmlReader.
        public virtual void Load(XmlReader reader)
        {
            IsLoading = true;
            _actualLoadingStatus = true;
            RemoveAll();
            fEntRefNodesPresent = false;
            fCDataNodesPresent = false;

            LoadState state;
            state.Document = this;
            state.Reader = reader;
            // .NET resets the flags in a finally block, which a throw caught by
            // zero mode's Catch.Run jumps over
            Exception error = Catch.Run(ref state, s_load);
            IsLoading = false;
            _actualLoadingStatus = false;
            if (error != null)
                throw error;
        }

        private static readonly CatchAction<LoadState> s_load = static (ref LoadState s) =>
        {
            XmlLoader loader = new XmlLoader();
            loader.Load(s.Document, s.Reader, s.Document._preserveWhitespace);
        };

        private struct LoadState
        {
            public XmlDocument Document;
            public XmlReader Reader;
        }

        // Loads the XML document from the specified string.
        public virtual void LoadXml(string xml)
        {
            XmlTextReaderImpl reader = new XmlTextReaderImpl(new StringReader(xml), NameTable);
            Load(reader);
            reader.Close();
        }

        //TextEncoding is the one from XmlDeclaration if there is any
        internal Encoding? TextEncoding
        {
            get
            {
                if (Declaration != null)
                {
                    string value = Declaration.Encoding;
                    if (value.Length > 0)
                    {
                        // Encoding.GetEncoding(value), as .NET 11 has it
                        // without the code-pages provider
                        Encoding? encoding = XmlTextReaderImpl.EncodingByName(value);
                        if (encoding == null)
                            throw new ArgumentException(SR.Format(DomSR.Argument_EncodingNotSupported, value), "name");
                        return encoding;
                    }
                }
                return null;
            }
        }

        public override string InnerText
        {
            set
            {
                throw new InvalidOperationException(DomSR.Xdom_Document_Innertext);
            }
        }

        public override string InnerXml
        {
            get
            {
                return base.InnerXml;
            }
            set
            {
                LoadXml(value);
            }
        }

        // Saves the XML document to the specified stream.
        public virtual void Save(Stream outStream)
        {
            XmlDOMTextWriter xw = new XmlDOMTextWriter(outStream, TextEncoding);
            if (!_preserveWhitespace)
                xw.Formatting = Formatting.Indented;
            WriteTo(xw);
            xw.Flush();
        }

        // Saves the XML document to the specified TextWriter.
        //
        // Note that this saves out the XML document with the character encoding
        // of the TextWriter, even if the encoding is different from the encoding
        // specified in the XmlDeclaration. In this case, the XmlDeclaration's
        // encoding attribute is ignored.
        public virtual void Save(TextWriter writer)
        {
            XmlDOMTextWriter xw = new XmlDOMTextWriter(writer);
            if (!_preserveWhitespace)
                xw.Formatting = Formatting.Indented;
            Save(xw);
        }

        // Saves the XML document to the specified XmlWriter.
        //
        // Note that this saves out the XML document with the character encoding
        // of the XmlWriter, even if the encoding is different from the encoding
        // specified in the XmlDeclaration. In this case, the XmlDeclaration's
        // encoding attribute is ignored.
        public virtual void Save(XmlWriter w)
        {
            XmlNode? n = this.FirstChild;
            if (n == null)
                return;
            if (w.WriteState == WriteState.Start)
            {
                if (n is XmlDeclaration)
                {
                    if (Standalone!.Length == 0)
                        w.WriteStartDocument();
                    else if (Standalone == "yes")
                        w.WriteStartDocument(true);
                    else if (Standalone == "no")
                        w.WriteStartDocument(false);
                    n = n.NextSibling;
                }
                else
                {
                    w.WriteStartDocument();
                }
            }
            while (n != null)
            {
                n.WriteTo(w);
                n = n.NextSibling;
            }
            w.Flush();
        }

        // Saves the node to the specified XmlWriter.
        //
        // Note that this saves out the XML document with the character encoding
        // of the XmlWriter, even if the encoding is different from the encoding
        // specified in the XmlDeclaration. In this case, the XmlDeclaration's
        // encoding attribute is ignored.
        public override void WriteTo(XmlWriter w)
        {
            WriteContentTo(w);
        }

        // Saves all the children of the node to the specified XmlWriter.
        //
        // Note that this saves out the XML document with the character encoding
        // of the XmlWriter, even if the encoding is different from the encoding
        // specified in the XmlDeclaration. In this case, the XmlDeclaration's
        // encoding attribute is ignored.
        public override void WriteContentTo(XmlWriter xw)
        {
            foreach (XmlNode n in this)
            {
                n.WriteTo(xw);
            }
        }

        // .NET's GetEventArgs and AfterEvent for NodeInserted and NodeRemoved:
        // the element lists listen (see XmlElementList).
        internal override bool BeforeChange(XmlNode node, XmlNode? oldParent, XmlNode? newParent)
        {
            return _elementLists != null && _elementLists.Count > 0;
        }

        internal override void AfterChange(XmlNode node, bool inserted)
        {
            if (_elementLists == null)
                return;
            for (int i = 0; i < _elementLists.Count; i++)
                _elementLists[i].ConcurrencyCheck(node, inserted);
        }

        // .NET's GetInsertEventArgsForLoad and the AfterEvent after it.
        internal void AfterChangeForLoad(XmlNode node)
        {
            if (_elementLists != null && _elementLists.Count > 0)
                AfterChange(node, true);
        }

        internal void AddElementList(XmlElementList list)
        {
            (_elementLists ??= new List<XmlElementList>()).Add(list);
        }

        internal void RemoveElementList(XmlElementList list)
        {
            _elementLists?.Remove(list);
        }

        internal string? Version
        {
            get
            {
                XmlDeclaration? decl = Declaration;
                if (decl != null)
                    return decl.Version;
                return null;
            }
        }

        internal string? Encoding
        {
            get
            {
                XmlDeclaration? decl = Declaration;
                if (decl != null)
                    return decl.Encoding;
                return null;
            }
        }

        internal string? Standalone
        {
            get
            {
                XmlDeclaration? decl = Declaration;
                if (decl != null)
                    return decl.Standalone;
                return null;
            }
        }

        public override string BaseURI
        {
            get { return baseURI; }
        }

        internal void SetBaseURI(string inBaseURI)
        {
            baseURI = inBaseURI;
        }

        internal override XmlNode AppendChildForLoad(XmlNode newChild, XmlDocument doc)
        {
            if (!IsValidChildType(newChild.NodeType))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_TypeConflict);

            if (!CanInsertAfter(newChild, LastChild))
                throw new InvalidOperationException(DomSR.Xdom_Node_Insert_Location);

            XmlLinkedNode newNode = (XmlLinkedNode)newChild;

            if (_lastChild == null)
            {
                newNode.next = newNode;
            }
            else
            {
                newNode.next = _lastChild.next;
                _lastChild.next = newNode;
            }

            _lastChild = newNode;
            newNode.SetParentForLoad(this);

            AfterChangeForLoad(newNode);

            return newNode;
        }
    }

    // From XmlLoader.cs
    internal sealed class XmlLoader
    {
        private XmlDocument? _doc;
        [ScopeSafe("an XmlLoader lives for one Load or InnerXml call (XmlDocument.cs: `new XmlLoader()`), and so does its inner reader", nameof(ParsePartialContent))]
        private XmlReader? _reader;
        private bool _preserveWhitespace;

        public XmlLoader()
        {
        }

        internal void Load(XmlDocument doc, XmlReader reader, bool preserveWhitespace)
        {
            _doc = doc;
            _reader = reader;
            _preserveWhitespace = preserveWhitespace;
            if (doc == null)
                throw new ArgumentException(DomSR.Xdom_Load_NoDocument);
            if (reader == null)
                throw new ArgumentException(DomSR.Xdom_Load_NoReader);
            doc.SetBaseURI(reader.BaseURI!);
            if (_reader.ReadState != ReadState.Interactive)
            {
                if (!_reader.Read())
                    return;
            }
            LoadDocSequence(doc);
        }

        //The function will start loading the document from where current XmlReader is pointing at.
        private void LoadDocSequence(XmlDocument parentDoc)
        {
            Debug.Assert(_reader != null);
            Debug.Assert(parentDoc != null);
            XmlNode? node;
            while ((node = LoadNode(true)) != null)
            {
                parentDoc.AppendChildForLoad(node, parentDoc);
                if (!_reader.Read())
                    return;
            }
        }

        internal XmlNode? ReadCurrentNode(XmlDocument doc, XmlReader reader)
        {
            _doc = doc;
            _reader = reader;
            // WS are optional only for loading (see XmlDocument.PreserveWhitespace)
            _preserveWhitespace = true;
            if (doc == null)
                throw new ArgumentException(DomSR.Xdom_Load_NoDocument);
            if (reader == null)
                throw new ArgumentException(DomSR.Xdom_Load_NoReader);

            if (reader.ReadState == ReadState.Initial)
            {
                reader.Read();
            }
            if (reader.ReadState == ReadState.Interactive)
            {
                XmlNode? n = LoadNode(true);
                Debug.Assert(n != null);

                // Move to the next node
                if (n.NodeType != XmlNodeType.Attribute)
                    reader.Read();

                return n;
            }

            return null;
        }

        private XmlNode? LoadNode(bool skipOverWhitespace)
        {
            XmlReader r = _reader!;
            XmlNode? parent = null;
            XmlElement? element;
            do
            {
                XmlNode? node;
                switch (r.NodeType)
                {
                    case XmlNodeType.Element:
                        bool fEmptyElement = r.IsEmptyElement;
                        element = _doc!.CreateElement(r.Prefix, r.LocalName, r.NamespaceURI);
                        element.IsEmpty = fEmptyElement;

                        if (r.MoveToFirstAttribute())
                        {
                            XmlAttributeCollection attributes = element.Attributes;
                            do
                            {
                                XmlAttribute attr = LoadAttributeNode();
                                attributes.Append(attr); // special case for load
                            }
                            while (r.MoveToNextAttribute());
                            r.MoveToElement();
                        }

                        // recursively load all children.
                        if (!fEmptyElement)
                        {
                            parent?.AppendChildForLoad(element, _doc);
                            parent = element;
                            continue;
                        }
                        else
                        {
                            node = element;
                            break;
                        }

                    case XmlNodeType.EndElement:
                        if (parent == null)
                        {
                            return null;
                        }
                        Debug.Assert(parent.NodeType == XmlNodeType.Element);
                        if (parent.ParentNode == null)
                        {
                            return parent;
                        }
                        parent = parent.ParentNode;
                        continue;

                    case XmlNodeType.EntityReference:
                        node = LoadEntityReferenceNode();
                        break;

                    case XmlNodeType.EndEntity:
                        Debug.Assert(parent == null);
                        return null;

                    case XmlNodeType.Attribute:
                        node = LoadAttributeNode();
                        break;

                    case XmlNodeType.Text:
                        node = _doc!.CreateTextNode(r.Value);
                        break;

                    case XmlNodeType.SignificantWhitespace:
                        node = _doc!.CreateSignificantWhitespace(r.Value);
                        break;

                    case XmlNodeType.Whitespace:
                        if (_preserveWhitespace)
                        {
                            node = _doc!.CreateWhitespace(r.Value);
                            break;
                        }
                        else if (parent == null && !skipOverWhitespace)
                        {
                            // if called from LoadEntityReferenceNode, just return null
                            return null;
                        }
                        else
                        {
                            continue;
                        }
                    case XmlNodeType.CDATA:
                        node = _doc!.CreateCDataSection(r.Value);
                        break;

                    case XmlNodeType.XmlDeclaration:
                        node = LoadDeclarationNode();
                        break;

                    case XmlNodeType.ProcessingInstruction:
                        node = _doc!.CreateProcessingInstruction(r.Name, r.Value);
                        break;

                    case XmlNodeType.Comment:
                        node = _doc!.CreateComment(r.Value);
                        break;

                    case XmlNodeType.DocumentType:
                        node = LoadDocumentTypeNode();
                        break;

                    default:
                        throw UnexpectedNodeType(r.NodeType);
                }

                Debug.Assert(node != null);
                if (parent != null)
                {
                    parent.AppendChildForLoad(node, _doc!);
                }
                else
                {
                    return node;
                }
            }
            while (r.Read());

            // when the reader ended before full subtree is read, return whatever we have created so far
            if (parent != null)
            {
                while (parent.ParentNode != null)
                {
                    parent = parent.ParentNode;
                }
            }

            return parent;
        }

        private XmlAttribute LoadAttributeNode()
        {
            Debug.Assert(_reader!.NodeType == XmlNodeType.Attribute);

            XmlReader r = _reader;
            XmlAttribute attr = _doc!.CreateAttribute(r.Prefix, r.LocalName, r.NamespaceURI);

            while (r.ReadAttributeValue())
            {
                XmlNode node;
                switch (r.NodeType)
                {
                    case XmlNodeType.Text:
                        node = _doc.CreateTextNode(r.Value);
                        break;
                    case XmlNodeType.EntityReference:
                        node = _doc.CreateEntityReference(r.LocalName);
                        if (r.CanResolveEntity)
                        {
                            r.ResolveEntity();
                            LoadAttributeValue(node);
                            // Code internally relies on the fact that an EntRef nodes has at least one child (even an empty text node). Ensure that this holds true,
                            // if the reader does not present any children for the ent-ref
                            if (node.FirstChild == null)
                            {
                                node.AppendChildForLoad(_doc.CreateTextNode(""), _doc);
                            }
                        }
                        break;
                    default:
                        throw UnexpectedNodeType(r.NodeType);
                }
                Debug.Assert(node != null);
                attr.AppendChildForLoad(node, _doc);
            }

            return attr;
        }

        private void LoadAttributeValue(XmlNode parent)
        {
            XmlReader r = _reader!;
            while (r.ReadAttributeValue())
            {
                XmlNode node;
                switch (r.NodeType)
                {
                    case XmlNodeType.Text:
                        node = _doc!.CreateTextNode(r.Value);
                        break;
                    case XmlNodeType.EndEntity:
                        return;
                    case XmlNodeType.EntityReference:
                        node = _doc!.CreateEntityReference(_reader!.LocalName);
                        if (r.CanResolveEntity)
                        {
                            r.ResolveEntity();
                            LoadAttributeValue(node);
                            // Code internally relies on the fact that an EntRef nodes has at least one child (even an empty text node). Ensure that this holds true,
                            // if the reader does not present any children for the ent-ref
                            if (node.FirstChild == null)
                            {
                                node.AppendChildForLoad(_doc!.CreateTextNode(""), _doc!);
                            }
                        }
                        break;
                    default:
                        throw UnexpectedNodeType(r.NodeType);
                }
                Debug.Assert(node != null);
                parent.AppendChildForLoad(node, _doc!);
            }

            return;
        }

        private XmlEntityReference LoadEntityReferenceNode()
        {
            Debug.Assert(_reader!.NodeType == XmlNodeType.EntityReference);
            XmlEntityReference eref = _doc!.CreateEntityReference(_reader.Name);
            if (_reader.CanResolveEntity)
            {
                _reader.ResolveEntity();
                while (_reader.Read() && _reader.NodeType != XmlNodeType.EndEntity)
                {
                    XmlNode? node = LoadNode(false);
                    if (node != null)
                    {
                        eref.AppendChildForLoad(node, _doc!);
                    }
                }
                // Code internally relies on the fact that an EntRef nodes has at least one child (even an empty text node). Ensure that this holds true,
                // if the reader does not present any children for the ent-ref
                if (eref.LastChild == null)
                    eref.AppendChildForLoad(_doc!.CreateTextNode(""), _doc);
            }
            return eref;
        }

        private XmlDeclaration LoadDeclarationNode()
        {
            Debug.Assert(_reader!.NodeType == XmlNodeType.XmlDeclaration);

            //parse data
            string? version = null;
            string? encoding = null;
            string? standalone = null;

            // Try first to use the reader to get the xml decl "attributes". Since not all readers are required to support this, it is possible to have
            // implementations that do nothing
            while (_reader.MoveToNextAttribute())
            {
                switch (_reader.Name)
                {
                    case "version":
                        version = _reader.Value;
                        break;
                    case "encoding":
                        encoding = _reader.Value;
                        break;
                    case "standalone":
                        standalone = _reader.Value;
                        break;
                    default:
                        Debug.Fail("Unknown reader name");
                        break;
                }
            }

            // For readers that do not break xml decl into attributes, we must parse the xml decl ourselves. We use version attr, b/c xml decl MUST contain
            // at least version attr, so if the reader implements them as attr, then version must be present
            if (version == null)
                ParseXmlDeclarationValue(_reader.Value, out version, out encoding, out standalone);

            return _doc!.CreateXmlDeclaration(version!, encoding, standalone);
        }

        // .NET parses the DTD here (see the header).
        private XmlDocumentType LoadDocumentTypeNode()
        {
            Debug.Assert(_reader!.NodeType == XmlNodeType.DocumentType);

            string? publicId = null;
            string? systemId = null;
            string internalSubset = _reader.Value;
            string localName = _reader.LocalName;
            while (_reader.MoveToNextAttribute())
            {
                switch (_reader.Name)
                {
                    case "PUBLIC":
                        publicId = _reader.Value;
                        break;
                    case "SYSTEM":
                        systemId = _reader.Value;
                        break;
                }
            }
            XmlDocumentType dtNode = _doc!.CreateDocumentType(localName, publicId, systemId, internalSubset);
            return dtNode;
        }

        // .NET's GetContext, without the DTD's parts: the namespaces, xml:space
        // and xml:lang in scope at node.
        private XmlNamespaceManager GetContext(XmlNode? node, out string? lang, out XmlSpace spaceMode)
        {
            lang = null;
            spaceMode = XmlSpace.None;
            HashSet<string> prefixes = new HashSet<string>();
            XmlNameTable nt = _doc!.NameTable;
            XmlNamespaceManager mgr = new XmlNamespaceManager(nt);
            bool bHasDefXmlnsAttr = false;

            // Process all xmlns, xmlns:prefix, xml:space and xml:lang attributes
            while (node != null && node != _doc)
            {
                XmlElement? element = node as XmlElement;
                if (element != null && element.HasAttributes)
                {
                    mgr.PushScope();
                    foreach (XmlAttribute attr in element.Attributes)
                    {
                        if (attr.Prefix == _doc.strXmlns && !prefixes.Contains(attr.LocalName))
                        {
                            // Make sure the next time we will not add this prefix
                            prefixes.Add(attr.LocalName);
                            mgr.AddNamespace(attr.LocalName, attr.Value);
                        }
                        else if (!bHasDefXmlnsAttr && attr.Prefix.Length == 0 && attr.LocalName == _doc.strXmlns)
                        {
                            // Save the case xmlns="..." where xmlns is the LocalName
                            mgr.AddNamespace("", attr.Value);
                            bHasDefXmlnsAttr = true;
                        }
                        else if (spaceMode == XmlSpace.None && attr.Prefix == _doc.strXml && attr.LocalName == _doc.strSpace)
                        {
                            // Save xml:space context
                            if (attr.Value == "default")
                                spaceMode = XmlSpace.Default;
                            else if (attr.Value == "preserve")
                                spaceMode = XmlSpace.Preserve;
                        }
                        else if (lang == null && attr.Prefix == _doc.strXml && attr.LocalName == _doc.strLang)
                        {
                            // Save xml:lag context
                            lang = attr.Value;
                        }
                    }
                }
                node = node.ParentNode;
            }
            return mgr;
        }

        internal XmlNamespaceManager ParsePartialContent(XmlNode parentNode, string innerxmltext, XmlNodeType nt)
        {
            //the function shouldn't be used to set innerxml for XmlDocument node
            Debug.Assert(parentNode.NodeType != XmlNodeType.Document);
            _doc = parentNode.OwnerDocument;
            Debug.Assert(_doc != null);
            XmlNamespaceManager mgr = GetContext(parentNode, out string? lang, out XmlSpace spaceMode);
            _reader = CreateInnerXmlReader(innerxmltext, nt, mgr, lang, spaceMode, _doc);
            _preserveWhitespace = true;
            bool bOrigLoading = _doc.IsLoading;
            _doc.IsLoading = true;
            PartialContentState state;
            state.Loader = this;
            state.Parent = parentNode;
            // .NET restores IsLoading and closes the reader in a finally block,
            // which a throw caught by zero mode's Catch.Run jumps over
            Exception error = Catch.Run(ref state, s_parsePartialContent);
            if (error == null)
                _doc.IsLoading = bOrigLoading;
            _reader.Close();
            if (error != null)
                throw error;
            return mgr;
        }

        private static readonly CatchAction<PartialContentState> s_parsePartialContent = static (ref PartialContentState s) =>
        {
            XmlLoader loader = s.Loader;
            XmlNode? node;
            while (loader._reader!.Read() && (node = loader.LoadNode(true)) != null)
            {
                s.Parent.AppendChildForLoad(node, loader._doc!);
            }
        };

        private struct PartialContentState
        {
            public XmlLoader Loader;
            public XmlNode Parent;
        }

        internal void LoadInnerXmlElement(XmlElement node, string innerxmltext)
        {
            //construct a tree underneath the node
            XmlNamespaceManager mgr = ParsePartialContent(node, innerxmltext, XmlNodeType.Element);
            //remove the duplicate namespace
            if (node.ChildNodes.Count > 0)
                RemoveDuplicateNamespace((XmlElement)node, mgr, false);
        }

        internal void LoadInnerXmlAttribute(XmlAttribute node, string innerxmltext)
        {
            ParsePartialContent(node, innerxmltext, XmlNodeType.Attribute);
        }

        private void RemoveDuplicateNamespace(XmlElement elem, XmlNamespaceManager mgr, bool fCheckElemAttrs)
        {
            //remove the duplicate attributes on current node first
            mgr.PushScope();
            XmlAttributeCollection attrs = elem.Attributes;
            int cAttrs = attrs.Count;
            if (fCheckElemAttrs && cAttrs > 0)
            {
                for (int i = cAttrs - 1; i >= 0; --i)
                {
                    XmlAttribute attr = attrs[i];
                    if (attr.Prefix == _doc!.strXmlns)
                    {
                        string? nsUri = mgr.LookupNamespace(attr.LocalName);
                        if (nsUri != null)
                        {
                            if (attr.Value == nsUri)
                                elem.Attributes.RemoveNodeAt(i);
                        }
                        else
                        {
                            // Add this namespace, so it we will behave correctly when setting "<bar xmlns:p="BAR"><foo2 xmlns:p="FOO"/></bar>" as
                            // InnerXml on this foo elem where foo is like this "<foo xmlns:p="FOO"></foo>"
                            // If do not do this, then we will remove the inner p prefix definition and will let the 1st p to be in scope for
                            // the subsequent InnerXml_set or setting an EntRef inside.
                            mgr.AddNamespace(attr.LocalName, attr.Value);
                        }
                    }
                    else if (attr.Prefix.Length == 0 && attr.LocalName == _doc.strXmlns)
                    {
                        string nsUri = mgr.DefaultNamespace;
                        if (nsUri != null)
                        {
                            if (attr.Value == nsUri)
                                elem.Attributes.RemoveNodeAt(i);
                        }
                        else
                        {
                            // Add this namespace, so it we will behave correctly when setting "<bar xmlns:p="BAR"><foo2 xmlns:p="FOO"/></bar>" as
                            // InnerXml on this foo elem where foo is like this "<foo xmlns:p="FOO"></foo>"
                            // If do not do this, then we will remove the inner p prefix definition and will let the 1st p to be in scope for
                            // the subsequent InnerXml_set or setting an EntRef inside.
                            mgr.AddNamespace(attr.LocalName, attr.Value);
                        }
                    }
                }
            }
            //now recursively remove the duplicate attributes on the children
            XmlNode? child = elem.FirstChild;
            while (child != null)
            {
                XmlElement? childElem = child as XmlElement;
                if (childElem != null)
                    RemoveDuplicateNamespace(childElem, mgr, true);
                child = child.NextSibling;
            }
            mgr.PopScope();
        }

        //The function is called when the expansion of an entity reference is
        //needed: with no DTD, only the predefined ones have text.
        internal void ExpandEntityReference(XmlEntityReference eref)
        {
            //when the ent ref is not associated w/ an entity, append an empty string text node as child
            _doc = eref.OwnerDocument;
            bool bOrigLoadingState = _doc!.IsLoading;
            _doc.IsLoading = true;
            switch (eref.Name)
            {
                case "lt":
                    eref.AppendChildForLoad(_doc.CreateTextNode("<"), _doc);
                    _doc.IsLoading = bOrigLoadingState;
                    return;
                case "gt":
                    eref.AppendChildForLoad(_doc.CreateTextNode(">"), _doc);
                    _doc.IsLoading = bOrigLoadingState;
                    return;
                case "amp":
                    eref.AppendChildForLoad(_doc.CreateTextNode("&"), _doc);
                    _doc.IsLoading = bOrigLoadingState;
                    return;
                case "apos":
                    eref.AppendChildForLoad(_doc.CreateTextNode("'"), _doc);
                    _doc.IsLoading = bOrigLoadingState;
                    return;
                case "quot":
                    eref.AppendChildForLoad(_doc.CreateTextNode("\""), _doc);
                    _doc.IsLoading = bOrigLoadingState;
                    return;
            }

            // no DTD, so no XmlEntity to expand from
            if (!(_doc.ActualLoadingStatus))
            {
                eref.AppendChildForLoad(_doc.CreateTextNode(""), _doc);
                _doc.IsLoading = bOrigLoadingState;
            }
            else
            {
                _doc.IsLoading = bOrigLoadingState;
                throw new XmlException(DomSR.Xml_UndeclaredParEntity, eref.Name);
            }
        }

        private static XmlTextReaderImpl CreateInnerXmlReader(string xmlFragment, XmlNodeType nt, XmlNamespaceManager mgr, string? lang, XmlSpace spaceMode, XmlDocument doc)
        {
            XmlTextReaderImpl tr = new XmlTextReaderImpl(xmlFragment, nt, doc.NameTable, mgr, lang, spaceMode);
            if (!(doc.ActualLoadingStatus))
            {
                tr.DisableUndeclaredEntityCheck = true;
            }
            return tr;
        }

        internal static void ParseXmlDeclarationValue(string strValue, out string? version, out string? encoding, out string? standalone)
        {
            version = null;
            encoding = null;
            standalone = null;
            XmlTextReaderImpl tempreader = new XmlTextReaderImpl(strValue);
            tempreader.Read();
            //get version info.
            if (tempreader.MoveToAttribute(nameof(version)))
                version = tempreader.Value;
            //get encoding info
            if (tempreader.MoveToAttribute(nameof(encoding)))
                encoding = tempreader.Value;
            //get standalone info
            if (tempreader.MoveToAttribute(nameof(standalone)))
                standalone = tempreader.Value;
            tempreader.Close();
        }

        internal static Exception UnexpectedNodeType(XmlNodeType nodetype)
        {
            return new InvalidOperationException(SR.Format(DomSR.Xml_UnexpectedNodeType, XmlReader.NodeTypeName(nodetype)));
        }
    }

    // The messages of .NET's Strings.resx that the DOM throws with.
    internal static class DomSR
    {
        internal const string Arg_CannotCreateNode = "Cannot create node of type {0}.";
        internal const string Argument_EncodingNotSupported = "'{0}' is not a supported encoding name. For information on defining a custom encoding, see the documentation for the Encoding.RegisterProvider method.";
        internal const string Xdom_Attr_InUse = "The 'Attribute' node cannot be inserted because it is already an attribute of another element.";
        internal const string Xdom_Attr_Name = "The attribute local name cannot be empty.";
        internal const string Xdom_Attr_Reserved_XmlNS = "The namespace declaration attribute has an incorrect 'namespaceURI': '{0}'.";
        internal const string Xdom_AttrCol_Insert = "The reference node must be a child of the current node.";
        internal const string Xdom_AttrCol_Object = "An 'Attributes' collection can only contain 'Attribute' objects.";
        internal const string Xdom_Document_Innertext = "The 'InnerText' of a 'Document' node is read-only and cannot be set.";
        internal const string Xdom_DualDeclarationNode = "This document already has an 'XmlDeclaration' node.";
        internal const string Xdom_DualDocumentElementNode = "This document already has a 'DocumentElement' node.";
        internal const string Xdom_DualDocumentTypeNode = "This document already has a 'DocumentType' node.";
        internal const string Xdom_Empty_LocalName = "The local name for elements or attributes cannot be null or an empty string.";
        internal const string Xdom_EntRef_SetVal = "'EntityReference' nodes have no support for setting value.";
        internal const string Xdom_Enum_ElementList = "The element list has changed. The enumeration operation failed to continue.";
        internal const string Xdom_Import = "Cannot import nodes of type '{0}'.";
        internal const string Xdom_Import_NullNode = "Cannot import a null node.";
        internal const string Xdom_IndexOutOfRange = "The index being passed in is out of range.";
        internal const string Xdom_Invalid_NT_String = "'{0}' does not represent any 'XmlNodeType'.";
        internal const string Xdom_InvalidCharacter_EntityReference = "Cannot create an 'EntityReference' node with a name starting with '#'.";
        internal const string Xdom_Load_NoDocument = "The document to be loaded could not be found.";
        internal const string Xdom_Load_NoReader = "There is no reader from which to load the document.";
        internal const string Xdom_NamedNode_Context = "The named node is from a different document context.";
        internal const string Xdom_Node_Insert_Child = "Cannot insert a node or any ancestor of that node as a child of itself.";
        internal const string Xdom_Node_Insert_Contain = "The current node cannot contain other nodes.";
        internal const string Xdom_Node_Insert_Context = "The node to be inserted is from a different document context.";
        internal const string Xdom_Node_Insert_Location = "Cannot insert the node in the specified location.";
        internal const string Xdom_Node_Insert_Path = "The reference node is not a child of this node.";
        internal const string Xdom_Node_Insert_TypeConflict = "The specified node cannot be inserted as the valid child of this node, because the specified node is the wrong type.";
        internal const string Xdom_Node_Modify_ReadOnly = "This node is read-only. It cannot be modified.";
        internal const string Xdom_Node_Null_Doc = "Cannot create a node without an owner document.";
        internal const string Xdom_Node_Remove_Child = "The node to be removed is not a child of this node.";
        internal const string Xdom_Node_Remove_Contain = "The current node cannot contain other nodes, so the node to be removed is not its child.";
        internal const string Xdom_Node_SetVal = "Cannot set a value on node type '{0}'.";
        internal const string Xdom_Set_InnerXml = "Cannot set the 'InnerXml' for the current node because it is either read-only or cannot have children.";
        internal const string Xdom_TextNode_SplitText = "The 'Text' node is not connected in the DOM live tree. No 'SplitText' operation could be performed.";
        internal const string Xdom_Version = "Wrong XML version information. The XML must match production \"VersionNum ::= '1.' [0-9]+\".";
        internal const string Xdom_WS_Char = "The string for whitespace contains an invalid character.";
        internal const string Xdom_standalone = "Wrong value for the XML declaration standalone attribute of '{0}'.";
        internal const string Xml_UndeclaredParEntity = "Reference to undeclared parameter entity '{0}'.";
        internal const string Xml_UnexpectedNodeType = "Unexpected XmlNodeType: '{0}'.";
    }
}
