#nullable enable annotations
using System;
using System.Diagnostics.Contracts;
using System.IO;

/// <summary>A path with cached information about a file or directory. Refresh reads it again.</summary>
public abstract class FileSystemInfo
{
    readonly string _original;
    readonly bool _directory;
    FileError _error;
    FileSystem.Status _status;
    bool _loaded;

    internal FileSystemInfo(string path, bool directory)
    {
        Contract.Requires(!string.IsNullOrEmpty(path));
        _original = path;
        _directory = directory;
        FullName = File.CheckPath(path);
        ReadOnlySpan<char> name = directory ? FullName : path;
        if (directory && Path.IsSeparator(name[^1]) && name.Length > Path.GetPathRoot(name).Length)
            name = name[..^1];
        Name = directory && name.Length == Path.GetPathRoot(name).Length
            ? new string(name) : new string(Path.GetFileName(name));
    }

    /// <summary>The absolute path.</summary>
    public string FullName { get; }

    /// <summary>The last name in the path.</summary>
    public string Name { get; }

    /// <summary>The extension, including its dot.</summary>
    public string Extension
    {
        get
        {
            for (int i = FullName.Length - 1; i >= 0 && !Path.IsSeparator(FullName[i]); i--)
                if (FullName[i] == '.') return FullName.Substring(i);
            return string.Empty;
        }
    }

    /// <summary>Whether the path exists and is of the requested kind.</summary>
    public bool Exists
    {
        get
        {
            if (!_loaded) Refresh();
            return _error == FileError.None && _status.IsDirectory == _directory;
        }
    }

    /// <summary>Updates the cached information, including whether the path exists.</summary>
    public void Refresh()
    {
        ReadOnlySpan<char> path = FullName;
        if (Path.IsSeparator(path[^1]) && path.Length > Path.GetPathRoot(path).Length)
            path = path[..^1];
        _error = FileSystem.EntryStatus(path, out _status);
        _loaded = true;
    }

    internal FileSystem.Status Status
    {
        get
        {
            if (!_loaded) Refresh();
            if (_error != FileError.None && _error != FileError.NotFound && _error != FileError.NotADirectory)
                throw File.Failure(FullName, _error, _directory);
            return _status;
        }
    }

    /// <summary>The last write time in UTC, or the file time epoch for a missing path.</summary>
    public DateTime LastWriteTimeUtc
    {
        get
        {
            FileSystem.Status status = Status;
            return _error == FileError.None
                ? DateTime.UnixEpoch.AddTicks(status.UnixTicks)
                : DateTime.FromFileTimeUtc(0);
        }
    }

    /// <summary>The last write time in local time.</summary>
    public DateTime LastWriteTime => LastWriteTimeUtc.ToLocalTime();

    /// <summary>Deletes the file or empty directory.</summary>
    public abstract void Delete();

    /// <summary>The path as supplied to the constructor.</summary>
    public override string ToString() => _original;
}

/// <summary>A file, named by path. Constructing one does not open the file.</summary>
public sealed class FileInfo : FileSystemInfo
{
    /// <summary>Describes the given file.</summary>
    public FileInfo(string fileName) : base(CheckFileName(fileName), false) { }

    static string CheckFileName(string fileName)
    {
        Contract.Requires(fileName != null);
        ArgumentNullException.ThrowIfNull(fileName);
        return fileName;
    }

    /// <summary>The number of bytes in the file.</summary>
    public long Length
    {
        get
        {
            FileSystem.Status status = Status;
            return Exists ? status.Size : throw File.Missing(FullName);
        }
    }

    /// <summary>The containing directory's path.</summary>
    public string? DirectoryName => Path.GetDirectoryName(FullName);

    /// <summary>The containing directory.</summary>
    public DirectoryInfo? Directory => DirectoryName is string name ? new DirectoryInfo(name) : null;

    /// <summary>Opens this file for reading.</summary>
    public FileStream OpenRead() => File.OpenRead(FullName);

    /// <summary>Creates or truncates this file.</summary>
    public FileStream Create() => File.Create(FullName);

    /// <inheritdoc/>
    public override void Delete()
    {
        File.Delete(FullName);
        Refresh();
    }
}

/// <summary>A directory, named by path.</summary>
public sealed class DirectoryInfo : FileSystemInfo
{
    /// <summary>Describes the given directory.</summary>
    public DirectoryInfo(string path) : base(path, true) { }

    /// <summary>The parent directory, or null for a root.</summary>
    public DirectoryInfo? Parent
    {
        get
        {
            string path = FullName;
            if (Path.IsSeparator(path[^1]) && path.Length > Path.GetPathRoot(path.AsSpan()).Length)
                path = path[..^1];
            string? parent = Path.GetDirectoryName(path);
            return parent == null ? null : new DirectoryInfo(parent);
        }
    }

    /// <summary>Creates the directory and its missing parents.</summary>
    public void Create()
    {
        Directory.Make(FullName);
        Refresh();
    }

    /// <inheritdoc/>
    public override void Delete() => Delete(false);

    /// <summary>Deletes the directory and optionally its contents.</summary>
    public void Delete(bool recursive)
    {
        Directory.Delete(FullName, recursive);
        Refresh();
    }
}
