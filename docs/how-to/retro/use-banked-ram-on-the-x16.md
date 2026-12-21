---
title: Keep data in the X16's banked RAM
index: 14
---

# Keep data in the X16's banked RAM

A program for the Commander X16 has 38 KB for its code and all its ordinary objects. The machine has
much more memory, 512 KB to 2 MB, but the processor can see only 8 KB of it at a time. Such a piece of
8 KB is called a **bank** ([The memory](build-for-cx16.html#the-memory)). An ordinary array can't be
there, because its elements would disappear whenever another bank is switched in.

The library has two collections that keep their elements in the banks: `BankedArray<T>` and
`BankedList<T>`. Under them is `Banks`, which copies bytes.

## A large array

This counts the prime numbers below `n`. It needs one flag for each number, and for 60,000 numbers
that is more than the 38 KB:

<!-- sample: samples/BankedDemo.cs sieve -->
```csharp
// Primes below n, with the flags in banked RAM: flag[i] is 1 for a composite.
static int CountPrimes(int n)
{
    BankedArray<byte> composite = BankedArray<byte>.Create(n);
    int count = 0;
    for (int i = 2; i < n; i++)
    {
        if (composite[i] != 0)
            continue;
        count++;
        for (int j = i * 2; j < n; j += i)
            composite[j] = 1;
    }
    return count;
}
```

`BankedArray<byte>.Create(n)` reserves the room and fills it with zeros. After that you use it with
`[i]`, like an array. An index out of range stops the program, as it does for a `List<T>`.

Each access switches the bank, copies one element and switches back. That takes a few hundred cycles
of the processor, against a few for an ordinary array. When you need many elements, copy them all at
once:

```csharp no-sample
BankedArray<int> counts = BankedArray<int>.Create(100000);   // 400 KB, zeroed
counts[5]++;

Span<int> part = stackalloc int[50];
counts.Read(0, part);       // elements 0 to 49, in one copy
part[0] = 7;
counts.Write(0, part);      // and back
```

- **The element type** can be a number or a struct, but it must not contain a reference to an object
  or a string. C# calls such a type unmanaged. An element may lie across the border between two banks.
- **If the banks are full,** `Create` returns an array that isn't there. Check `counts.IsCreated`.

## A list that grows

`BankedList<T>` has `Add`, `AddRange`, `[i]`, `Read`, `RemoveAt` and `Clear`:

```csharp no-sample
BankedList<int> scores = BankedList<int>.Create();
for (int i = 0; i < 5000; i++)
    scores.Add(i * 10);
int last = scores[scores.Count - 1];      // 49990
```

The variable `scores` is a **handle**, a small value that points to the list. If you copy it, both
copies are the same list, as with a `List<T>`.

When the list is full, it doubles its size. If it was the last thing that took room in the banks, it
grows where it is. Otherwise it moves to a new place, and the old place stays reserved until you free
it as the next section shows. So create the list that will grow most last.

## Free the room again

There is no garbage collector for the banks. Room is handed out from front to back, and you take it
back in the opposite order. Remember the position with `Banks.Mark()`, and go back to it later:

```csharp no-sample
int mark = Banks.Mark();
BankedArray<int> level = BankedArray<int>.Create(20000);
// ... play the level ...
Banks.Release(mark);        // level must not be used after this
```

`Banks.Reset()` takes back everything. `Banks.Available` says how many bytes are left. `Banks.Alloc(count)`
reserves bytes for your own use and returns their address.

<a id="banked-ram"></a>

## Copy bytes yourself

`Banks` treats all the banks as one long row of bytes, numbered from 0. `Banks.Size` is how many there
are:

```csharp no-sample
Banks.Write(100000, tile);  // an address in all the banks, one after another
Banks.Read(100000, tile);
Banks.Fill(0, Banks.Size, 0);
int b = Banks.Peek(5);          // -1 outside the banks
```

```text
 Banks.Write(100000, tile)

 address 100000 = bank 13, offset 1696   (8192 bytes a bank; address 0 is
                                          bank 1 when there are no code banks)

  fixed RAM            window $A000            banked RAM
  +--------+   copy   +-----------+   bank    +--------+--------+-----
  | tile[] | -------> | bank 13   | <-------- | bank 12| bank 13| ...
  +--------+          +-----------+  switched +--------+--------+-----
                                     back after
```

- A copy may cross from one bank into the next.
- A copy that doesn't fit in the banks returns `false` and does nothing.
- At the start the banks hold whatever was in them, so don't expect zeros.
- **Don't mix the two ways by accident.** `Banks.Write` to an address of your choice can overwrite a
  `BankedArray`. Get the address from `Banks.Alloc` if the program uses both.

The emulator starts with 512 KB. The X16's system keeps bank 0, which leaves 63 banks for you. With 2
MB there are 255. If your program is so big that the build put [code in
banks](fit-code-on-the-x16.html), that code comes first, and you have that many fewer.

During the copy the interrupts are off, and `Banks` puts back the bank that was there before. The bank
is chosen by the byte at address `$00`.

<a id="loading-a-file-into-the-banks"></a>

## Load a file into the banks

`Banks.Load` reads a whole file from the disk straight into the banks. It returns the number of bytes,
or -1 if it can't:

```csharp no-sample
int length = Banks.Load(0, "level1.bin");     // or "data/level1.bin"
```

This needs far less code than `File`. A program that only loads a file was 6 KB with `Banks.Load` and
24 KB when it read the file with `File` and wrote it to the banks.

- The name must be ASCII, and it starts from the current folder of the drive the program came from.
- **Leave enough room.** The length isn't known before the file is read. A file longer than the banks
  from that address on overwrites what is there.

See also: [Use files on the X16](use-files-on-the-x16.html) and [Fit a large program on the
X16](fit-code-on-the-x16.html). The samples are
[`BankedDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BankedDemo.cs) and
[`BankedListDemo.cs`](https://github.com/OnurGumus/zero-csharp/blob/master/samples/BankedListDemo.cs).
