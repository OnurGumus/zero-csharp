// Link the F# fixture's native wrapper with the last mass on a read-only
// page. A store there is a bug even when it writes back the original bits.
#include <stdlib.h>
#include <sys/mman.h>
#include <unistd.h>

extern void zero_simd_wasmloops_NBodySample_Kernel__advance(unsigned char *, int);

void wasmloops_NBodySample_Kernel__advance(void *array, int steps)
{
    abort(); // The four-element call must use the optimized path.
}

int main(void)
{
    size_t page = (size_t)getpagesize();
    unsigned char *memory = mmap(NULL, 2 * page, PROT_READ | PROT_WRITE,
                                 MAP_ANON | MAP_PRIVATE, -1, 0);
    if (memory == MAP_FAILED) return 1;
    // The array is four structs of seven doubles after a 16-byte header.
    double *fields = (double *)(memory + page - 27 * sizeof(double));
    unsigned char *array = (unsigned char *)fields - 16;
    *(int *)(array + 8) = 4;
    for (int i = 0; i < 4; ++i) fields[7 * i] = i;
    fields[6] = 1.0;
    fields[13] = 2.0;
    if (mprotect(memory + page, page, PROT_READ) != 0) return 2;
#ifdef __linux__
    // The IL guard passes the payload directly on Linux.
    array = (unsigned char *)fields;
#endif
    zero_simd_wasmloops_NBodySample_Kernel__advance(array, 1);
    return fields[0] == 0.0002 && fields[7] == 0.9999 ? 0 : 3;
}
