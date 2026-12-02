// A member zero mode's XmlSerializer can't do yet: the generator names it
// (ZERO020) instead of leaving a gap (sdk/test/run.sh, xml_serializer).
using System;
using System.Xml.Serialization;

public class Event
{
    public DateTime When { get; set; }
    public object Payload { get; set; }
}

static class Program
{
    static void Main()
    {
        var serializer = new XmlSerializer(typeof(Event));
    }
}
