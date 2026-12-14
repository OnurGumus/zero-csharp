using System;
using System.Data.Common;

[AttributeUsage(AttributeTargets.Method)]
sealed class NoEscapeAttribute : Attribute;

// Proof inputs only. These methods are never run against a database.
static class Rows
{
    static string Name(DbDataReader reader) => reader.GetString(0);
    static int Measure(string value) => value.Length;

    [NoEscape]
    static int ArenaRowLengths(Arena arena, DbDataReader reader)
    {
        int total = 0;
        while (reader.Read())
        {
            unsafe
            {
                // SAFETY: only a number leaves this row.
                using (arena.OpenObjectScope())
                    total += Measure(Name(reader));
            }
        }
        return total;
    }

    [NoEscape]
    static string ArenaRowCopy(Arena arena, DbDataReader reader)
    {
        // SAFETY: the previous allocator outlives this row.
        unsafe
        {
            using var row = arena.OpenObjectScope();
            return row.CopyOut(Name(reader));
        }
    }

    // Negative control. The checker must identify the store inside Retain.
    static string? saved;
    static void Retain(string value) => saved = value;

    [NoEscape]
    static void ArenaRowEscape(Arena arena, DbDataReader reader)
    {
        unsafe
        {
            using (arena.OpenObjectScope())
                Retain(Name(reader));
        }
    }
}
