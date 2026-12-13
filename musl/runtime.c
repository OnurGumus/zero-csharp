// FileSystem.cs uses glibc's names. On Linux x64 and arm64 musl's stat
// and dirent already have the 64-bit layouts it reads on each architecture.
// As in android/runtime.c, no target headers are needed to build this object.
int stat(const char *path, void *buffer);
int lstat(const char *path, void *buffer);
void *readdir(void *dir);

int __xstat64(int version, const char *path, void *buffer)
{
    (void)version;
    return stat(path, buffer);
}

// Some musl releases provide open64 only as a header alias. Both
// supported Linux targets already use 64-bit file offsets with open.
int open(const char *path, int flags, ...);
int open64(const char *path, int flags, unsigned mode)
{
    return open(path, flags, mode);
}

int fstat(int fd, void *buffer);
int __fxstat64(int version, int fd, void *buffer)
{
    (void)version;
    return fstat(fd, buffer);
}

int __lxstat64(int version, const char *path, void *buffer)
{
    (void)version;
    return lstat(path, buffer);
}

void *readdir64(void *dir)
{
    return readdir(dir);
}
