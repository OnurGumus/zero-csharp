// For the debugger test: locals to read at a breakpoint on the marked line.
using System;

int total = 0;
for (int i = 1; i <= 9; i++)
    total += i;
var item = new Item { Count = total };
ReadOnlySpan<char> word = item.Title;
Out.Line($"{total}"); // the breakpoint
Out.Line(word);

sealed class Item
{
    public string Title { get; } = "zero";
    public int Count;
}
