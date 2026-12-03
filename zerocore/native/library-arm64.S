// A native library's startup (NativeLib=Shared, Linux arm64): the dynamic
// loader runs every .init_array entry when the library loads, before any of
// its exports can be called. This one sets up zerocore (static fields), as an
// executable's main does. The .fini_array entry runs when it unloads (dlclose,
// and when the process ends): zerocore deletes the thread-local keys it made,
// which would outlive the library otherwise. Executables don't link this file.
// Nothing tells the two apart: when the process ends, a thread still inside
// one of the library's exports may find its keys gone and stop with a
// FailFast (see ThreadKeys).
    .section .init_array, "aw"
    .p2align 3
    .xword zero_library_init

    .section .fini_array, "aw"
    .p2align 3
    .xword zero_library_fini

    .text
    .p2align 2
zero_library_init:
    b ZeroInitializeLibrary

    .p2align 2
zero_library_fini:
    b ZeroShutdownLibrary

    .section .note.GNU-stack, "", @progbits
