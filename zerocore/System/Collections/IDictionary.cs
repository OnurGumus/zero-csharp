#nullable enable annotations
namespace System.Collections;

public struct DictionaryEntry
{
    public DictionaryEntry(object key, object? value) { Key = key; Value = value; }
    public object Key { get; set; }
    public object? Value { get; set; }
    public readonly void Deconstruct(out object key, out object? value) { key = Key; value = Value; }
    public override readonly string ToString() => "[" + Key + ", " + Value + "]";
}

public interface IDictionaryEnumerator : IEnumerator
{
    object Key { get; }
    object? Value { get; }
    DictionaryEntry Entry { get; }
}

public interface IDictionary : ICollection
{
    object? this[object key] { get; set; }
    ICollection Keys { get; }
    ICollection Values { get; }
    bool IsReadOnly { get; }
    bool IsFixedSize { get; }
    bool Contains(object key);
    void Add(object key, object? value);
    void Clear();
    new IDictionaryEnumerator GetEnumerator();
    void Remove(object key);
}
