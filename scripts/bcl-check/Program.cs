global using System;
global using System.Collections;
global using System.Collections.Generic;
global using System.IO;
global using System.Numerics;
global using System.Text;
using ZeroInt = ZeroTest.BigInteger;

int iterations = args.Length > 0 ? int.Parse(args[0]) : 1000;
var random = new Random(12345);
int checks = 0;
void Check(bool valid, string what)
{
    if (!valid) throw new Exception($"{what} at check {checks}");
    checks++;
}

foreach (string input in new[] { "0", "+0", "-0", " \t-42\r\n", "\v1\f", "123\0\0",
    "123 \0", "123\0 ", "\u00a01", "1\u2002", "", "+", " - 1", "000001234567890" })
{
    bool valid = BigInteger.TryParse(input, out var expected);
    bool parsed = ZeroInt.TryParse(input, out var actual);
    Check(valid == parsed && expected.ToString() == actual.ToString(),
        "BigInteger parsing " + input.Replace("\0", "\\0"));
}

var origin = new Uri("https://user:pw@EXAMPLE.org:443/a/b?q=1#old");
var zeroOrigin = new ZeroTest.Uri(origin.OriginalString);
foreach (string path in new[] { "", "../x", " ./a ", "/x", "//example.net:8080/y", "?q=2", "#new",
    "a\\b", "%2e%2E/x", "%41%7e%2F", "a b", "%CE%BB", "[a]", "😀", "./a//b/../", "a%2Fb" })
{
    var expected = new Uri(origin, path);
    var actual = new ZeroTest.Uri(zeroOrigin, path);
    Check(expected.AbsoluteUri == actual.AbsoluteUri && expected.ToString() == actual.ToString(),
        $"relative URI {path} expected {expected.AbsoluteUri} ({expected}), got {actual.AbsoluteUri} ({actual})");
}
foreach (string host in new[] { "example.org", "example.org:65535", "example.org:65536",
    "a@b@host", "foo[]", "a..b", "bad|host", "[::1]:80", "[abc]", "[::1]x" })
{
    string url = "http://" + host + "/";
    Check(Uri.TryCreate(url, UriKind.Absolute, out var a) ==
        ZeroTest.Uri.TryCreate(url, ZeroTest.UriKind.Absolute, out var b) &&
        a?.AbsoluteUri == b?.AbsoluteUri, "URI host " + host);
}
foreach (string data in new[] { "%", "%FF", "%e2%82", "%00", "%C0%80", "%ED%A0%80", "%F4%90%80%80",
    "%FF%20%CD%E2%82%AC%BD", "%25%2F%3F%23%40", "λ%CE%BB", "%f0%9f%98%80" })
    Check(Uri.UnescapeDataString(data) == ZeroTest.Uri.UnescapeDataString(data), "unescape " + data);

foreach (string path in new[] { "a b", "one/two", "a\\b", "aλ", "/%2e/x", "/%2F" })
{
    var expected = new UriBuilder(origin) { Path = path, Query = "?k=%41", Fragment = "a b" };
    var actual = new ZeroTest.UriBuilder(zeroOrigin) { Path = path, Query = "?k=%41", Fragment = "a b" };
    Check(expected.Uri.AbsoluteUri == actual.Uri.AbsoluteUri, "URI builder " + path);
}

var heap = new PriorityQueue<int, int>();
var zeroHeap = new ZeroTest.PriorityQueue<int, int>();
var set = new SortedSet<int>();
var zeroSet = new ZeroTest.SortedSet<int>();
var map = new SortedDictionary<int, int>();
var zeroMap = new ZeroTest.SortedDictionary<int, int>();
Encoding[] encodings = [Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode,
    Encoding.UTF32, new UTF32Encoding(true, false), Encoding.ASCII, Encoding.Latin1];
for (int i = 0; i < iterations; i++)
{
    byte[] bytes = new byte[random.Next(1, 80)];
    random.NextBytes(bytes);
    // Invalid byte runs must survive verbatim, even next to a valid UTF-8 scalar.
    var encoded = new StringBuilder();
    for (int j = 0; j < bytes.Length; j++)
        encoded.Append('%').Append(bytes[j].ToString((j & 1) == 0 ? "X2" : "x2"));
    string data = encoded.ToString();
    Check(Uri.UnescapeDataString(data) == ZeroTest.Uri.UnescapeDataString(data), "escaped bytes " + data);

    var a = new BigInteger(bytes);
    var b = new BigInteger(bytes.AsSpan(0, random.Next(1, bytes.Length + 1)));
    if (b.IsZero) b = -1;
    if ((i & 1) != 0) b = -b;
    var x = ZeroInt.Parse(a.ToString());
    var y = ZeroInt.Parse(b.ToString());
    Check((a + b).ToString() == (x + y).ToString(), "sum");
    Check((a - b).ToString() == (x - y).ToString(), "difference");
    Check((a * b).ToString() == (x * y).ToString(), "product");
    var q = ZeroInt.DivRem(x, y, out var r);
    Check((a / b).ToString() == q.ToString() && (a % b).ToString() == r.ToString(), "division");

    var list = new LinkedList<byte>(bytes);
    var zeroList = new ZeroTest.LinkedList<byte>(bytes);
    var last = list.Last!;
    var zeroLast = zeroList.Last!;
    list.Remove(last);
    zeroList.Remove(zeroLast);
    Check(zeroLast.List == null && zeroLast.Next == null && zeroLast.Previous == null,
        "detached linked node");
    list.AddFirst(last);
    zeroList.AddFirst(zeroLast);
    list.AddAfter(last, bytes[0]);
    zeroList.AddAfter(zeroLast, bytes[0]);
    Check(System.Linq.Enumerable.SequenceEqual(list, zeroList) &&
        zeroLast.Next!.Previous == zeroLast && zeroList.Last!.Value == list.Last!.Value,
        "linked node reinsertion");

    int key = random.Next(33);
    if ((i & 3) < 2)
    {
        Check(set.Add(key) == zeroSet.Add(key), "set insertion");
        map[key] = zeroMap[key] = i;
    }
    else
    {
        Check(set.Remove(key) == zeroSet.Remove(key), "set removal");
        Check(map.Remove(key) == zeroMap.Remove(key), "map removal");
    }
    Check(System.Linq.Enumerable.SequenceEqual(set, zeroSet), "set order");
    Check(System.Linq.Enumerable.SequenceEqual(map, zeroMap), "map order");
    heap.Enqueue(i, key);
    zeroHeap.Enqueue(i, key);
    if ((i & 3) != 0) Check(heap.Dequeue() == zeroHeap.Dequeue(), "heap order");

    var encoding = encodings[i % encodings.Length];
    int split = random.Next(bytes.Length + 1);
    var segment = new ArraySegment<byte>(bytes).Slice(split);
    var zeroSegment = new ZeroTest.ArraySegment<byte>(bytes).Slice(split);
    Check(zeroSegment.Array == bytes && zeroSegment.Offset == split &&
        segment.AsSpan().SequenceEqual(zeroSegment.ToArray()), "segment view");
    var values = System.Buffers.SearchValues.Create(bytes.AsSpan(0, split));
    var zeroValues = ZeroTest.SearchValues.Create(bytes.AsSpan(0, split));
    ReadOnlySpan<byte> tail = segment;
    Check(tail.IndexOfAny(values) == ZeroTest.MemoryExtensions.IndexOfAny(tail, zeroValues) &&
        tail.LastIndexOfAnyExcept(values) == ZeroTest.MemoryExtensions.LastIndexOfAnyExcept(tail, zeroValues),
        "byte searches");

    char[] chars = new char[encoding.GetMaxCharCount(bytes.Length) + 4];
    var decoder = new ZeroTest.Decoder(encoding);
    int first = decoder.GetChars(bytes.AsSpan(0, split), chars, false);
    int rest = decoder.GetChars(bytes.AsSpan(split), chars.AsSpan(first), true);
    Check(new string(chars, 0, first + rest) == encoding.GetString(bytes), "decoder " + encoding.WebName);
    string text = "x😀" + Encoding.Unicode.GetString(bytes) + "λ";
    int middle = random.Next(text.Length + 1);
    var letters = System.Buffers.SearchValues.Create(text.AsSpan(0, middle));
    var zeroLetters = ZeroTest.SearchValues.Create(text.AsSpan(0, middle));
    ReadOnlySpan<char> suffix = text.AsSpan(middle);
    Check(suffix.LastIndexOfAny(letters) == ZeroTest.MemoryExtensions.LastIndexOfAny(suffix, zeroLetters) &&
        suffix.IndexOfAnyExcept(letters) == ZeroTest.MemoryExtensions.IndexOfAnyExcept(suffix, zeroLetters),
        "character searches");

    var encoder = new ZeroTest.Encoder(encoding);
    byte[] output = new byte[encoding.GetMaxByteCount(text.Length)];
    int n = encoder.GetBytes(text.AsSpan(0, middle), output, false);
    n += encoder.GetBytes(text.AsSpan(middle), output.AsSpan(n), true);
    Check(output.AsSpan(0, n).SequenceEqual(encoding.GetBytes(text)), "encoder " + encoding.WebName);

    long value = random.NextInt64() * ((i & 1) == 0 ? -1 : 1);
    using var memory = new MemoryStream();
    using var writer = new ZeroTest.BinaryWriter(memory, encoding, true);
    writer.Write7BitEncodedInt64(value);
    writer.Write(text);
    using var reference = new MemoryStream();
    using var expected = new BinaryWriter(reference, encoding, true);
    expected.Write7BitEncodedInt64(value);
    expected.Write(text);
    Check(memory.ToArray().AsSpan().SequenceEqual(reference.ToArray()), "binary representation");
    memory.Position = 0;
    using var reader = new ZeroTest.BinaryReader(memory, encoding, true);
    Check(reader.Read7BitEncodedInt64() == value && reader.ReadString() ==
        encoding.GetString(encoding.GetBytes(text)), "binary read");
}
Console.WriteLine($"{checks} checks passed");
