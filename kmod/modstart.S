// Linked first: marks where the __modules section (zerocore's module list,
// see zerocore/Runtime/Startup.cs) starts. A module is a relocatable object,
// so no linker defines __start___modules for us.
    .section __modules, "aw"
    .p2align 3
    .global __start___modules
__start___modules:
