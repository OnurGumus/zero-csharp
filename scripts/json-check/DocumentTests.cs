using System;
using System.Text;
using Net = System.Text.Json;
using Zero = ZeroJson;

static class DocumentTests
{
    public static void Run()
    {
        Comments();
        DeepValues();
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void Comments()
    {
        foreach (string text in new[] { "/*c*/", "1 /*c*/", "/*c*/ 1" })
        foreach (bool advance in new[] { false, true })
        foreach (bool tryParse in new[] { false, true })
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            var net = new Net.Utf8JsonReader(bytes, new Net.JsonReaderOptions
                { CommentHandling = Net.JsonCommentHandling.Allow, AllowMultipleValues = true });
            var zero = new Zero.Utf8JsonReader(bytes, new Zero.JsonReaderOptions
                { CommentHandling = Zero.JsonCommentHandling.Allow, AllowMultipleValues = true });
            if (advance)
            {
                net.Read();
                zero.Read();
                if (text[0] == '1') { net.Read(); zero.Read(); }
            }
            string netError = null, zeroError = null;
            try
            {
                if (tryParse) Net.JsonDocument.TryParseValue(ref net, out _);
                else Net.JsonDocument.ParseValue(ref net);
            }
            catch (ArgumentException e) { netError = e.Message; }
            try
            {
                if (tryParse) Zero.JsonDocument.TryParseValue(ref zero, out _);
                else Zero.JsonDocument.ParseValue(ref zero);
            }
            catch (ArgumentException e) { zeroError = e.Message; }
            Check(netError != null && netError == zeroError, $"comment rejection: {text}");
            Check(net.BytesConsumed == zero.BytesConsumed &&
                (int)net.TokenType == (int)zero.TokenType, "reader moved on rejection");
        }
    }

    static void DeepValues()
    {
        string nested = new string('[', 130) + "{\"x\":1}" + new string(']', 130);
        string text = "{\"before\":0,\"value\":" + nested + ",\"after\":2}";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Zero.Utf8JsonReader(bytes, new Zero.JsonReaderOptions { MaxDepth = 200 });
        reader.Read();
        reader.Read();
        reader.Read();
        reader.Read();
        using (var document = Zero.JsonDocument.ParseValue(ref reader))
            Check(document.RootElement.GetRawText() == nested, "ParseValue depth");
        Check(reader.TokenType == Zero.JsonTokenType.EndArray && reader.Read() &&
            reader.ValueTextEquals("after"), "ParseValue reader position");

        Zero.JsonElement clone;
        using (var document = Zero.JsonDocument.Parse(text, new Zero.JsonDocumentOptions { MaxDepth = 200 }))
            clone = document.RootElement.GetProperty("value").Clone();
        Check(clone.GetRawText() == nested, "clone raw text after disposal");
        var element = clone;
        for (int i = 0; i < 130; i++) element = element[0];
        Check(element.GetProperty("x").GetInt32() == 1, "clone rebased rows");

        using var commented = Zero.JsonDocument.Parse("{\"a\": [1,/*c*/{\"b\":2},]}",
            new Zero.JsonDocumentOptions { CommentHandling = Zero.JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var inner = commented.RootElement.GetProperty("a").Clone();
        Check(inner.GetRawText() == "[1,/*c*/{\"b\":2},]" &&
            inner[1].GetProperty("b").GetInt32() == 2, "clone comments and row offsets");
    }
}
