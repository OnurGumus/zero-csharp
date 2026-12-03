// new XmlSerializer(typeof(T)): the SDK's generator writes the code for T in
// zero mode and on ZeroTarget=dotnet with lib/'s types; with .NET's types
// .NET's own XmlSerializer runs. All three must print the same
// (sdk/test/run.sh, xml_serializer).
using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

public class Library
{
    [XmlAttribute("city")]
    public string City { get; set; }

    [XmlArray("shelf"), XmlArrayItem("book")]
    public List<Book> Books { get; set; } = new List<Book>();
}

public class Book
{
    [XmlAttribute]
    public int Id { get; set; }
    public string Title { get; set; }
    public double Price { get; set; }
}

static class Program
{
    static void Main()
    {
        var library = new Library { City = "Turin" };
        library.Books.Add(new Book { Id = 7, Title = "Dune", Price = 9.5 });
        library.Books.Add(new Book { Id = 8, Title = "Emma & co", Price = 4 });
        var serializer = new XmlSerializer(typeof(Library));
        var text = new StringWriter();
        serializer.Serialize(text, library);
        Console.WriteLine(text.ToString());
        var back = (Library)serializer.Deserialize(new StringReader(text.ToString()));
        Console.WriteLine(back.City + ": " + back.Books.Count + " books, last " + back.Books[1].Title);
    }
}
