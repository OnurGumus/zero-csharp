// LogInformation("Order {Id}", id) and the rest.
//
// .NET has one form of each, with params object?[]: the caller makes the
// array and a box for each number, which nothing would free here. So a
// message with up to six values has generic forms, which take them as they
// are, and make those objects only if somebody listens, in the call's Round.
//
// Priorities: the forms with an exception come first, as LogError(null, "text")
// is one. Then those without an array, also for a value of type object. An
// array of objects or strings is the values themselves, as for params, if the
// caller declares it as one: hence the forms with AsValues, before all others.
using System;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.Extensions.Logging
{
    /// <summary>Never passed: it tells the forms for a whole array from those with params.</summary>
    public readonly struct AsValues;

    public static class LoggerExtensions
    {
        internal static readonly Func<LogValues, Exception?, string> Text = static (values, _) => values.ToString();

        static void Write(ILogger logger, LogLevel level, EventId id, Exception? error, string? message)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, null, Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message), error, Text);
            round.Dispose();
        }

        static void Write<T0>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0]), error, Text);
            round.Dispose();
        }

        static void Write<T0, T1>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0, T1 arg1)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0, arg1], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0, arg1]), error, Text);
            round.Dispose();
        }

        static void Write<T0, T1, T2>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0, T1 arg1, T2 arg2)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0, arg1, arg2], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0, arg1, arg2]), error, Text);
            round.Dispose();
        }

        static void Write<T0, T1, T2, T3>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0, arg1, arg2, arg3], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0, arg1, arg2, arg3]), error, Text);
            round.Dispose();
        }

        static void Write<T0, T1, T2, T3, T4>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0, arg1, arg2, arg3, arg4], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0, arg1, arg2, arg3, arg4]), error, Text);
            round.Dispose();
        }

        static void Write<T0, T1, T2, T3, T4, T5>(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, [arg0, arg1, arg2, arg3, arg4, arg5], Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, [arg0, arg1, arg2, arg3, arg4, arg5]), error, Text);
            round.Dispose();
        }

        static void WriteAll(ILogger logger, LogLevel level, EventId id, Exception? error, string? message, object?[]? args)
        {
            Caller caller = Caller.Of(logger, level);
            if (!caller.Needed) return;
            if (!caller.KeepsNothing)
            {
                caller.LogCopy(logger, level, id, error, message, args, Text);
                return;
            }
            Temporary.Scope round = Round.Open();
            logger.Log(level, id, new LogValues(caller, message, args), error, Text);
            round.Dispose();
        }

        [OverloadResolutionPriority(3)] public static void LogTrace(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Trace, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Trace, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogTrace(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Trace, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogTrace(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Trace, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogTrace(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Trace, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Trace, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Trace, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Trace, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Trace, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Trace, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogTrace<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Trace, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogTrace(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Trace, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogTrace(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Trace, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogTrace(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Trace, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Trace, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Trace, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Trace, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Trace, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Trace, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Trace, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogTrace(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Trace, eventId, null, message, args);
        public static void LogTrace(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Trace, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogTrace(this ILogger logger, string? message) => Write(logger, LogLevel.Trace, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Trace, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Trace, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Trace, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Trace, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Trace, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogTrace<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Trace, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogTrace(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Trace, default, null, message, args);
        public static void LogTrace(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Trace, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void LogDebug(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Debug, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Debug, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogDebug(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Debug, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogDebug(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Debug, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogDebug(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Debug, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Debug, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Debug, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Debug, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Debug, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Debug, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogDebug<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Debug, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogDebug(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Debug, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogDebug(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Debug, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogDebug(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Debug, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Debug, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Debug, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Debug, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Debug, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Debug, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Debug, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogDebug(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Debug, eventId, null, message, args);
        public static void LogDebug(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Debug, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogDebug(this ILogger logger, string? message) => Write(logger, LogLevel.Debug, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Debug, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Debug, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Debug, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Debug, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Debug, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogDebug<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Debug, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogDebug(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Debug, default, null, message, args);
        public static void LogDebug(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Debug, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void LogInformation(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Information, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Information, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Information, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Information, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Information, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Information, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Information, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogInformation(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Information, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogInformation(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Information, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogInformation(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Information, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Information, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Information, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Information, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Information, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Information, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogInformation<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Information, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogInformation(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Information, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogInformation(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Information, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogInformation(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Information, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Information, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Information, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Information, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Information, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Information, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Information, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogInformation(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Information, eventId, null, message, args);
        public static void LogInformation(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Information, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogInformation(this ILogger logger, string? message) => Write(logger, LogLevel.Information, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Information, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Information, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Information, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Information, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Information, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogInformation<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Information, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogInformation(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Information, default, null, message, args);
        public static void LogInformation(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Information, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void LogWarning(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Warning, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Warning, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogWarning(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Warning, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogWarning(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Warning, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogWarning(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Warning, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Warning, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Warning, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Warning, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Warning, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Warning, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogWarning<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Warning, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogWarning(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Warning, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogWarning(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Warning, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogWarning(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Warning, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Warning, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Warning, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Warning, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Warning, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Warning, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Warning, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogWarning(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Warning, eventId, null, message, args);
        public static void LogWarning(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Warning, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogWarning(this ILogger logger, string? message) => Write(logger, LogLevel.Warning, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Warning, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Warning, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Warning, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Warning, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Warning, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogWarning<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Warning, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogWarning(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Warning, default, null, message, args);
        public static void LogWarning(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Warning, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void LogError(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Error, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogError<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Error, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Error, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Error, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Error, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Error, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Error, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogError(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Error, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogError(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Error, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogError(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Error, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogError<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Error, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Error, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Error, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Error, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Error, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogError<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Error, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogError(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Error, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogError(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Error, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogError(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Error, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogError<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Error, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Error, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Error, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Error, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Error, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Error, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogError(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Error, eventId, null, message, args);
        public static void LogError(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Error, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogError(this ILogger logger, string? message) => Write(logger, LogLevel.Error, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogError<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Error, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Error, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Error, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Error, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Error, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogError<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Error, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogError(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Error, default, null, message, args);
        public static void LogError(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Error, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void LogCritical(this ILogger logger, EventId eventId, Exception? exception, string? message) => Write(logger, LogLevel.Critical, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Critical, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogCritical(this ILogger logger, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Critical, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogCritical(this ILogger logger, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Critical, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void LogCritical(this ILogger logger, Exception? exception, string? message) => Write(logger, LogLevel.Critical, default, exception, message);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0>(this ILogger logger, Exception? exception, string? message, T0 arg0) => Write(logger, LogLevel.Critical, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Critical, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Critical, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Critical, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3, T4>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Critical, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void LogCritical<T0, T1, T2, T3, T4, T5>(this ILogger logger, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Critical, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void LogCritical(this ILogger logger, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Critical, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void LogCritical(this ILogger logger, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Critical, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void LogCritical(this ILogger logger, EventId eventId, string? message) => Write(logger, LogLevel.Critical, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0>(this ILogger logger, EventId eventId, string? message, T0 arg0) => Write(logger, LogLevel.Critical, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Critical, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Critical, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Critical, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3, T4>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Critical, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3, T4, T5>(this ILogger logger, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Critical, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogCritical(this ILogger logger, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Critical, eventId, null, message, args);
        public static void LogCritical(this ILogger logger, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Critical, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void LogCritical(this ILogger logger, string? message) => Write(logger, LogLevel.Critical, default, null, message);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0>(this ILogger logger, string? message, T0 arg0) => Write(logger, LogLevel.Critical, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1>(this ILogger logger, string? message, T0 arg0, T1 arg1) => Write(logger, LogLevel.Critical, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, LogLevel.Critical, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, LogLevel.Critical, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3, T4>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, LogLevel.Critical, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void LogCritical<T0, T1, T2, T3, T4, T5>(this ILogger logger, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, LogLevel.Critical, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void LogCritical(this ILogger logger, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, LogLevel.Critical, default, null, message, args);
        public static void LogCritical(this ILogger logger, string? message, params object?[]? args) => WriteAll(logger, LogLevel.Critical, default, null, message, args);

        [OverloadResolutionPriority(3)] public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message) => Write(logger, logLevel, eventId, exception, message);
        [OverloadResolutionPriority(3)] public static void Log<T0>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0) => Write(logger, logLevel, eventId, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, logLevel, eventId, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, logLevel, eventId, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, logLevel, eventId, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3, T4>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, logLevel, eventId, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3, T4, T5>(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, logLevel, eventId, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, logLevel, eventId, exception, message, args);
        [OverloadResolutionPriority(2)] public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, logLevel, eventId, exception, message, args);
        [OverloadResolutionPriority(3)] public static void Log(this ILogger logger, LogLevel logLevel, Exception? exception, string? message) => Write(logger, logLevel, default, exception, message);
        [OverloadResolutionPriority(3)] public static void Log<T0>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0) => Write(logger, logLevel, default, exception, message, arg0);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0, T1 arg1) => Write(logger, logLevel, default, exception, message, arg0, arg1);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, logLevel, default, exception, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, logLevel, default, exception, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3, T4>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, logLevel, default, exception, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(3)] public static void Log<T0, T1, T2, T3, T4, T5>(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, logLevel, default, exception, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(4)] public static void Log(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, logLevel, default, exception, message, args);
        [OverloadResolutionPriority(2)] public static void Log(this ILogger logger, LogLevel logLevel, Exception? exception, string? message, params object?[]? args) => WriteAll(logger, logLevel, default, exception, message, args);
        [OverloadResolutionPriority(1)] public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, string? message) => Write(logger, logLevel, eventId, null, message);
        [OverloadResolutionPriority(1)] public static void Log<T0>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0) => Write(logger, logLevel, eventId, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0, T1 arg1) => Write(logger, logLevel, eventId, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, logLevel, eventId, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, logLevel, eventId, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3, T4>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, logLevel, eventId, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3, T4, T5>(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, logLevel, eventId, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, logLevel, eventId, null, message, args);
        public static void Log(this ILogger logger, LogLevel logLevel, EventId eventId, string? message, params object?[]? args) => WriteAll(logger, logLevel, eventId, null, message, args);
        [OverloadResolutionPriority(1)] public static void Log(this ILogger logger, LogLevel logLevel, string? message) => Write(logger, logLevel, default, null, message);
        [OverloadResolutionPriority(1)] public static void Log<T0>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0) => Write(logger, logLevel, default, null, message, arg0);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0, T1 arg1) => Write(logger, logLevel, default, null, message, arg0, arg1);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0, T1 arg1, T2 arg2) => Write(logger, logLevel, default, null, message, arg0, arg1, arg2);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3) => Write(logger, logLevel, default, null, message, arg0, arg1, arg2, arg3);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3, T4>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4) => Write(logger, logLevel, default, null, message, arg0, arg1, arg2, arg3, arg4);
        [OverloadResolutionPriority(1)] public static void Log<T0, T1, T2, T3, T4, T5>(this ILogger logger, LogLevel logLevel, string? message, T0 arg0, T1 arg1, T2 arg2, T3 arg3, T4 arg4, T5 arg5) => Write(logger, logLevel, default, null, message, arg0, arg1, arg2, arg3, arg4, arg5);
        [OverloadResolutionPriority(2)] public static void Log(this ILogger logger, LogLevel logLevel, string? message, object?[]? args, AsValues _ = default) => WriteAll(logger, logLevel, default, null, message, args);
        public static void Log(this ILogger logger, LogLevel logLevel, string? message, params object?[]? args) => WriteAll(logger, logLevel, default, null, message, args);

        /// <summary>What is logged until it is disposed carries this text and its values.</summary>
        [OverloadResolutionPriority(1)] public static IDisposable? BeginScope<T0>(this ILogger logger, string messageFormat, T0 arg0) =>
            Shown(logger) ? Begin(logger, messageFormat, [arg0]) : NullScope.Instance;
        [OverloadResolutionPriority(1)] public static IDisposable? BeginScope<T0, T1>(this ILogger logger, string messageFormat, T0 arg0, T1 arg1) =>
            Shown(logger) ? Begin(logger, messageFormat, [arg0, arg1]) : NullScope.Instance;
        [OverloadResolutionPriority(1)] public static IDisposable? BeginScope<T0, T1, T2>(this ILogger logger, string messageFormat, T0 arg0, T1 arg1, T2 arg2) =>
            Shown(logger) ? Begin(logger, messageFormat, [arg0, arg1, arg2]) : NullScope.Instance;
        [OverloadResolutionPriority(1)] public static IDisposable? BeginScope<T0, T1, T2, T3>(this ILogger logger, string messageFormat, T0 arg0, T1 arg1, T2 arg2, T3 arg3) =>
            Shown(logger) ? Begin(logger, messageFormat, [arg0, arg1, arg2, arg3]) : NullScope.Instance;
        [OverloadResolutionPriority(2)] public static IDisposable? BeginScope(this ILogger logger, string messageFormat, object?[]? args, AsValues _ = default) =>
            Shown(logger) ? Begin(logger, messageFormat, args) : NullScope.Instance;
        public static IDisposable? BeginScope(this ILogger logger, string messageFormat, params object?[]? args) =>
            Shown(logger) ? Begin(logger, messageFormat, args) : NullScope.Instance;

        // A factory's logger copies the values for those that may keep them. A
        // logger without one gets copies here, as in Write.
        static IDisposable? Begin(ILogger logger, string messageFormat, object?[]? args)
        {
            ILogger target = logger is IFilteredLogger filtered ? filtered.Target : logger;
            if (target is IFilteredLogger or IKeepsNothing) return logger.BeginScope(new LogValues(messageFormat, args));
            Caller caller = Caller.Here();
            using var own = Caller.EnterHeap();
            return logger.BeginScope(new LogValues(Caller.Copy(messageFormat), caller.Copy(args)));
        }

        static bool Shown(ILogger logger)
        {
            ArgumentNullException.ThrowIfNull(logger);
            return logger is not IFilteredLogger { UsesScopes: false };
        }
    }

    public static class LoggerFactoryExtensions
    {
        /// <summary>A logger with T's name as its category.</summary>
        public static ILogger<T> CreateLogger<T>(this ILoggerFactory factory) => new Logger<T>(factory);
    }
}
