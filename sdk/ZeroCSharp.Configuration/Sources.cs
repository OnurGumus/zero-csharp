#nullable enable annotations
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Microsoft.Extensions.Configuration;

public sealed partial class ConfigurationBuilder
{
    string? _basePath;

    public ConfigurationBuilder SetBasePath(string basePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(basePath);
        using var home = _home.Enter();
        _basePath = Path.GetFullPath(basePath);
        return this;
    }

    public ConfigurationBuilder AddJsonFile(string path, bool optional = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var home = _home.Enter();
        _sources.Add(new JsonFileSource(this, home.Changed ? new string(path.AsSpan()) : path, optional));
        return this;
    }

    sealed class JsonFileSource(ConfigurationBuilder builder, string path, bool optional) : Source
    {
        internal override void Load(Dictionary<string, string?> values)
        {
            string file = Path.IsPathRooted(path) ? path :
                Path.Combine(builder._basePath ?? Path.GetDirectoryName(Environment.ProcessPath)
                    ?? Directory.GetCurrentDirectory(), path);
            if (!FileStream.TryOpen(file, FileMode.Open, FileAccess.Read,
                    out var stream, out FileError error))
            {
                // DOS and UEFI report every failed open as Other. As in
                // File.Failure, treat a failed read-open there as missing.
                if (error == FileError.NotFound || (error == FileError.Other &&
                    System.Runtime.Platform.ZeroSystem() is OperatingSystem.Dos or OperatingSystem.Uefi))
                {
                    if (optional) return;
                    throw new FileNotFoundException("Configuration file not found: " + file, file);
                }
                throw new IOException("Cannot read configuration file: " + file);
            }
            LoadJson(stream!, values);
        }
    }

    public ConfigurationBuilder AddJsonStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var home = _home.Enter();
        _sources.Add(new JsonStreamSource(stream));
        return this;
    }

    sealed class JsonStreamSource(Stream stream) : Source
    {
        internal override void Load(Dictionary<string, string?> values) => LoadJson(stream, values);
    }

    static void LoadJson(Stream stream, Dictionary<string, string?> values)
    {
        // Buffer and close before parsing. Throws in zero mode skip finally.
        Catch.TryDefer(stream.Dispose, out var cleanup);
        var input = new MemoryStream();
        stream.CopyTo(input);
        stream.Dispose();
        cleanup.Cancel();
        var bytes = new ReadOnlyMemory<byte>(input.GetBuffer(), 0, (int)input.Length);
        if (bytes.Length >= 3 && bytes.Span[0] == 0xef &&
            bytes.Span[1] == 0xbb && bytes.Span[2] == 0xbf)
            bytes = bytes.Slice(3);
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
        });
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("Top-level JSON element must be an object.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in doc.RootElement.EnumerateObject())
            Visit(property.Value, property.Name, seen, values);
    }

    static void Visit(JsonElement element, string path, HashSet<string> seen,
        Dictionary<string, string?> values)
    {
        string? value;
        if (element.ValueKind == JsonValueKind.Object)
        {
            bool empty = true;
            foreach (var item in element.EnumerateObject())
            {
                Visit(item.Value, path + ":" + item.Name, seen, values);
                empty = false;
            }
            if (!empty) return;
            value = null;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (var item in element.EnumerateArray())
                Visit(item, path + ":" + (index++).ToString(), seen, values);
            if (index != 0) return;
            value = "";
        }
        else
            value = element.ValueKind == JsonValueKind.Null ? null : element.ToString();

        if (!seen.Add(path))
            throw new FormatException("A duplicate key '" + path + "' was found.");
        values[path] = value;
    }

    public ConfigurationBuilder AddEnvironmentVariables(string? prefix = null)
    {
        using var home = _home.Enter();
        string filter = (prefix ?? "").Replace("__", ":");
        _sources.Add(new EnvironmentSource(home.Changed ? new string(filter.AsSpan()) : filter));
        return this;
    }

    sealed class EnvironmentSource(string filter) : Source
    {
        internal override void Load(Dictionary<string, string?> values)
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() &&
                !OperatingSystem.IsMacOS() && !OperatingSystem.IsAndroid()) return;

            var environment = new ProcessStartInfo().Environment;
            foreach (string name in environment.Keys)
            {
                string key = name.Replace("__", ":");
                if (key.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
                    values[key.Substring(filter.Length)] = environment[name];
            }
        }
    }

    public ConfigurationBuilder AddCommandLine(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        using var home = _home.Enter();
        if (home.Changed)
        {
            var copy = new string[args.Length];
            for (int i = 0; i < args.Length; i++) copy[i] = new string(args[i].AsSpan());
            args = copy;
        }
        _sources.Add(new CommandLineSource(args));
        return this;
    }

    sealed class CommandLineSource(string[] args) : Source
    {
        internal override void Load(Dictionary<string, string?> values)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string token = args[i];
                int equals = token.IndexOf('=');
                int prefix = token.StartsWith("--", StringComparison.Ordinal) ? 2 :
                    token.StartsWith('/') ? 1 : 0;
                if (prefix == 0 && token.StartsWith('-'))
                {
                    if (equals < 0) continue;
                    throw new FormatException("The short switch '" + token +
                        "' is not defined in the switch mappings.");
                }
                int count = ConfigurationKeys.KeyLength(token.Length, prefix, equals);
                if (count < 0) continue;
                if (equals < 0 && ++i == args.Length) break;
                values[new string(token.AsSpan(prefix, count))] = equals < 0
                    ? new string(args[i].AsSpan()) : token.Substring(equals + 1);
            }
        }
    }
}
