// What lib/ adds to .NET's own types, on real .NET's: C# 14 extension
// members, since these types are the BCL's here.
using System;
using System.IO;

public static class ZeroMemoryExtensions
{
    // lib/Str.cs: zerocore's string has these as extensions.
    public static bool SequenceEqual(this string? text, ReadOnlySpan<char> other) => text.AsSpan().SequenceEqual(other);
    public static bool Contains(this ReadOnlySpan<char> span, ReadOnlySpan<char> value) => span.IndexOf(value) >= 0;
}

#if ZERO_DOTNET_BCL
// In lib/ these are members of the types themselves, found without a using:
// so these are in the global namespace.
public static class ZeroStreamExtensions
{
    extension(MemoryStream stream)
    {
        /// <summary>lib/Streams.cs: the stream's bytes, without a copy.</summary>
        public ReadOnlySpan<byte> AsSpan()
            => stream.TryGetBuffer(out ArraySegment<byte> buffer) ? buffer.AsSpan(0, (int)stream.Length) : stream.ToArray();
    }

    extension(FileStream)
    {
        /// <summary>lib/Streams.cs: opens the file, or says why it couldn't.</summary>
        public static bool TryOpen(string path, FileMode mode, FileAccess access, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FileStream? stream, out FileError error, int bufferSize = 4096)
        {
            try
            {
                stream = new FileStream(path, mode, access, FileShare.ReadWrite, bufferSize);
                error = FileError.None;
                return true;
            }
            catch (Exception e)
            {
                stream = null;
                error = e switch
                {
                    FileNotFoundException or DirectoryNotFoundException => FileError.NotFound,
                    UnauthorizedAccessException when System.IO.Directory.Exists(path) => FileError.IsADirectory,
                    UnauthorizedAccessException => FileError.AccessDenied,
                    IOException when mode == FileMode.CreateNew && System.IO.File.Exists(path) => FileError.AlreadyExists,
                    PathTooLongException or ArgumentException => FileError.InvalidPath,
                    _ => FileError.Other,
                };
                return false;
            }
        }
    }
}
#endif

namespace System.Security.Cryptography
{
    static class ZeroCryptoExtensions
    {
        extension(ChaCha20Poly1305 cipher)
        {
            // lib/CryptoChaCha.cs: Decrypt that says false for a wrong tag,
            // for lib/EncryptedStream.cs.
            internal bool TryDecrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag,
                Span<byte> plaintext, ReadOnlySpan<byte> associatedData)
            {
                try
                {
                    cipher.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
                    return true;
                }
                catch (AuthenticationTagMismatchException)
                {
                    return false;
                }
            }
        }
    }
}


#if ZERO_DOTNET_BCL
// The BCL's task builder never calls Catch.RunStep. ExecutionContext
// carries a RunAsync's cleanup across awaits and thread switches instead.
public static partial class Catch
{
    internal sealed class BclScope
    {
        // A nested synchronous Run gets its own identity, while retaining
        // the operation an async continuation must return to.
        internal sealed class Context(BclScope scope)
        {
            internal readonly BclScope Scope = scope;
        }

        internal static readonly System.Threading.AsyncLocal<Context?> Current = new();
        readonly System.Collections.Generic.LinkedList<Action> _actions = new();
        bool _finished;

        internal readonly struct Entry(BclScope owner, System.Collections.Generic.LinkedListNode<Action> node)
        {
            internal bool Cancel()
            {
                if (owner == null)
                    return false;
                lock (owner)
                {
                    if (owner._finished || node.List == null)
                        return false;
                    owner._actions.Remove(node);
                    node.Value = null!;
                    return true;
                }
            }
        }

        internal Deferred Add(Action action)
        {
            lock (this)
            {
                if (_finished)
                    throw new InvalidOperationException("The Catch.RunAsync callback has already finished.");
                return new Deferred(new Entry(this, _actions.AddFirst(action)));
            }
        }

        internal static async System.Threading.Tasks.Task<Exception?> RunAsync(Func<System.Threading.Tasks.Task> body)
        {
            var scope = new BclScope();
            Exception? error = Run(() =>
            {
                Context? previous = Current.Value;
                Current.Value = new Context(scope);
                try { return body() ?? throw new InvalidOperationException("Catch.RunAsync needs a task."); }
                finally { Current.Value = previous; }
            }, out System.Threading.Tasks.Task? task);
            if (error == null)
            {
                await task!.ConfigureAwait(System.Threading.Tasks.ConfigureAwaitOptions.SuppressThrowing);
                error = task.Failure;
            }
            lock (scope)
                scope._finished = true;
            // After that point neither Add nor Cancel can mutate the list.
            while (scope._actions.First is { } item)
            {
                scope._actions.RemoveFirst();
                Action action = item.Value;
                item.Value = null!;
                if (error != null)
                    Run(action);
            }
            return error;
        }
    }
}

// lib/Catch.cs calls these on lib/'s own FileStream, Socket and Task.
static class ZeroCatchExtensions
{
    // Catch.Keep: lib/'s stream has a record with Catch.Run to take off its
    // list. The BCL's has none: nothing closes it after a throw but its own
    // Dispose (or the GC).
    internal static void KeepOpen(this System.IO.FileStream stream) { }
    internal static void KeepOpen(this System.Net.Sockets.Socket socket) { }

    extension(System.Threading.Tasks.Task task)
    {
        // lib/Tasks.cs: what a faulted or canceled task ended with, or null.
        internal Exception? Failure => task.IsFaulted ? task.Exception.InnerException
            : task.IsCanceled ? new System.Threading.Tasks.TaskCanceledException(task) : null;
    }
}
#endif
