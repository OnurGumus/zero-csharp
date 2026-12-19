---
title: Text and data formats
index: 0
---

# Text and data formats

A customer enters a name and an amount. You want to check the input,
print a receipt and save the order. Each step needs a different kind of text.

1. [Read the input](read-input.html). Learn what happens to the Enter key
   and how to give the next customer a fresh line without allocating
   another string each time.
2. [Recognize a pattern](match-patterns.html) when a piece of information,
   such as a date, is buried in a longer line.
3. [Format the receipt](format-text.html). Line up the quantities and
   display two decimal places. [Choose the customer's culture](use-cultures-and-sort-text.html)
   when the decimal separator and date format depend on the reader.

## Choose how to read a saved order

| What the program needs | JSON | XML |
|---|---|---|
| Read fields in order without building a document tree | [Read and write tokens](read-and-write-json.html) | [Read and write nodes](read-and-write-xml.html) |
| Look up a field again or edit a document | [Use JSON documents](use-json-documents.html) | [Work with an XML document](read-and-write-xml.html) |
| Load and save a whole object with known fields | [Turn objects into JSON and back](serialize-json.html) | [Turn objects into XML and back](serialize-xml.html) |

For example, a sales report can read each order amount and add it to a
running total. In zero mode, `Utf8JsonReader` needs the [entire JSON
document in one span](read-and-write-json.html#read) before it starts.
You save memory by skipping the step of building a tree of objects.
