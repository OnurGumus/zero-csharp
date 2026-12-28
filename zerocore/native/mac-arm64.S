// arm64.S for macOS: the same routines, as a Mach-O object. Apple's arm64
// calling convention agrees with Linux's for every register used here; the
// differences are the assembler's: C symbols start with an underscore, and
// there are no .type or .note.GNU-stack directives.
//
// Storing an object reference, as arm64 code compiled by bflat does it.
//
// A garbage collector needs to know about every such store, so the compiler
// routes them through these functions and passes arguments in registers of
// its own choosing. That calling convention is why they're in assembly.
// Without a garbage collector they only have to do the store, but in order, as
// .NET does: a thread that reads the reference must find the object whole (its
// type, its fields), so all that was written before it goes first (stlr).

    .text

// x14: address to store to (advanced by 8 on return)
// x15: the object reference
    .globl _RhpAssignRefArm64
    .globl _RhpCheckedAssignRefArm64
_RhpAssignRefArm64:
_RhpCheckedAssignRefArm64:
    stlr    x15, [x14]
    add     x14, x14, #8
    ret

// Copying a reference from one place to another (struct copies).
// x13: address to load from (advanced by 8 on return)
// x14: address to store to (advanced by 8 on return)
// x15: scratch
    .globl _RhpByRefAssignRefArm64
_RhpByRefAssignRefArm64:
    ldr     x15, [x13], #8
    stlr    x15, [x14]
    add     x14, x14, #8
    ret

// Calling an interface method on an object whose type isn't known at build
// time (see Runtime/InterfaceDispatch.cs). The call arrives here with the
// method's own arguments in place, plus:
// x0:  the object
// x11: the call site's dispatch cell
//
// Fast path: after its first call, the cell's second word points at a cache
// of four entries, each a class and the method it resolved to. If the object's
// class is among them, jump. x9, x10 and x12 are free to use here.
    .globl _RhpInitialDynamicInterfaceDispatch
_RhpInitialDynamicInterfaceDispatch:
    cbz     x0, 1f                  // null: let the slow path report it
    ldr     x9, [x11, #8]
    tst     x9, #3
    b.ne    1f                      // not a cache pointer yet
    ldr     x10, [x0]               // the object's class
    ldr     x12, [x9]
    cmp     x10, x12
    b.eq    2f
    ldr     x12, [x9, #16]!         // next entry
    cmp     x10, x12
    b.eq    2f
    ldr     x12, [x9, #16]!
    cmp     x10, x12
    b.eq    2f
    ldr     x12, [x9, #16]!
    cmp     x10, x12
    b.ne    1f
2:
    ldr     x9, [x9, #8]
    cbz     x9, 1f                  // entry claimed but not filled in yet
    br      x9

// Slow path: find the method, put every argument register back, and jump to it.
1:
    stp     x29, x30, [sp, #-224]!
    mov     x29, sp
    stp     x0, x1, [sp, #16]
    stp     x2, x3, [sp, #32]
    stp     x4, x5, [sp, #48]
    stp     x6, x7, [sp, #64]
    str     x8, [sp, #80]           // where a large struct result goes
    stp     q0, q1, [sp, #96]
    stp     q2, q3, [sp, #128]
    stp     q4, q5, [sp, #160]
    stp     q6, q7, [sp, #192]
    mov     x1, x11
    bl      _RhpResolveInterfaceMethod
    mov     x9, x0
    ldp     x0, x1, [sp, #16]
    ldp     x2, x3, [sp, #32]
    ldp     x4, x5, [sp, #48]
    ldp     x6, x7, [sp, #64]
    ldr     x8, [sp, #80]
    ldp     q0, q1, [sp, #96]
    ldp     q2, q3, [sp, #128]
    ldp     q4, q5, [sp, #160]
    ldp     q6, q7, [sp, #192]
    ldp     x29, x30, [sp], #224
    br      x9

// Fibers (../lib/Fibers.cs): switching from one stack to another.
//
// ZeroFiberSwitch saves what a function must keep for its caller (x19-x30
// and the low halves of v8-v15) on the current stack, stores the stack
// pointer in *x0, and resumes the stack x1 points at, which an earlier switch,
// or ZeroFiberInit, left the same way. x18 is left alone: it is the
// platform's on macOS and Windows.
// x0: where to store this stack's pointer
// x1: the stack pointer to resume
    .globl _ZeroFiberSwitch
_ZeroFiberSwitch:
    sub     sp, sp, #160
    stp     x19, x20, [sp]
    stp     x21, x22, [sp, #16]
    stp     x23, x24, [sp, #32]
    stp     x25, x26, [sp, #48]
    stp     x27, x28, [sp, #64]
    stp     x29, x30, [sp, #80]
    stp     d8, d9, [sp, #96]
    stp     d10, d11, [sp, #112]
    stp     d12, d13, [sp, #128]
    stp     d14, d15, [sp, #144]
    mov     x9, sp
    str     x9, [x0]
    mov     sp, x1
    ldp     x19, x20, [sp]
    ldp     x21, x22, [sp, #16]
    ldp     x23, x24, [sp, #32]
    ldp     x25, x26, [sp, #48]
    ldp     x27, x28, [sp, #64]
    ldp     x29, x30, [sp, #80]
    ldp     d8, d9, [sp, #96]
    ldp     d10, d11, [sp, #112]
    ldp     d12, d13, [sp, #128]
    ldp     d14, d15, [sp, #144]
    add     sp, sp, #160
    ret

// Prepares a new stack so that switching to it calls entry(argument) there:
// the frame ZeroFiberSwitch would have left, returning to ZeroFiberStart.
// x0: the stack's top; x1: its bottom (unused here); x2: entry; x3: argument
// x0 on return: the stack pointer to give ZeroFiberSwitch
    .globl _ZeroFiberInit
_ZeroFiberInit:
    and     x0, x0, #0xfffffffffffffff0
    sub     x0, x0, #160
    mov     x9, x0
    add     x10, x0, #160
1:
    stp     xzr, xzr, [x9], #16
    cmp     x9, x10
    b.ne    1b
    stp     x3, x2, [x0]            // x19: argument, x20: entry
    adr     x9, ZeroFiberStart
    str     x9, [x0, #88]           // x30: where the switch returns to
    ret

// sp is the stack's top here, 16-byte aligned.
// The entry never returns: it switches away for good.
ZeroFiberStart:
    mov     x0, x19
    blr     x20
    brk     #1

// Catch.Run (../Runtime/Catch.cs): ZeroCatchCall saves the same frame as
// ZeroFiberSwitch, stores its stack pointer in *x0 and calls x1(x2). When the
// callback returns, or a throw inside it calls ZeroCatchJump with that stack
// pointer, the frame comes back and ZeroCatchCall returns.
// x0: where to store the frame's stack pointer; x1: callback; x2: its argument
    .globl _ZeroCatchCall
_ZeroCatchCall:
    sub     sp, sp, #160
    stp     x19, x20, [sp]
    stp     x21, x22, [sp, #16]
    stp     x23, x24, [sp, #32]
    stp     x25, x26, [sp, #48]
    stp     x27, x28, [sp, #64]
    stp     x29, x30, [sp, #80]
    stp     d8, d9, [sp, #96]
    stp     d10, d11, [sp, #112]
    stp     d12, d13, [sp, #128]
    stp     d14, d15, [sp, #144]
    mov     x9, sp
    str     x9, [x0]
    mov     x0, x2
    blr     x1
    mov     x0, sp

// x0: the stack pointer ZeroCatchCall stored
    .globl _ZeroCatchJump
_ZeroCatchJump:
    mov     sp, x0
    ldp     x19, x20, [sp]
    ldp     x21, x22, [sp, #16]
    ldp     x23, x24, [sp, #32]
    ldp     x25, x26, [sp, #48]
    ldp     x27, x28, [sp, #64]
    ldp     x29, x30, [sp, #80]
    ldp     d8, d9, [sp, #96]
    ldp     d10, d11, [sp, #112]
    ldp     d12, d13, [sp, #128]
    ldp     d14, d15, [sp, #144]
    add     sp, sp, #160
    ret

// The compiler's module list. On Linux the linker gives zerocore the bounds of
// the __modules section as __start___modules and __stop___modules. Mach-O
// linkers name a section's bounds section$start$... and section$end$..., and
// lld can't alias other names to them, so this table stands in: mac/modules.h
// copies the section's entries into it before the program starts. zerocore
// skips null entries. A program has one module per compilation, so 16 is
// plenty; modules.h stops with a message if there are more.
// (No .subsections_via_symbols in this file: the table and its end label stay
// together, in this order, whatever the linker strips or reorders.)
    .data
    .p2align 3
    .globl ___start___modules
    .globl ___stop___modules
___start___modules:
    .space 8 * 16
___stop___modules:
    .quad 0

// Which system this is, for lib/FileSystem.cs: 3, macOS. (1 Linux x64,
// 2 Linux arm64, 3 macOS, 4 Windows, 5 UEFI, 6 WebAssembly, 7 DOS,
// 8 a microcontroller, 9 the Commodore 64.)
    .text
    .globl _ZeroSystem
    .p2align 2
_ZeroSystem:
    mov     w0, #3
    ret

// ZeroFrameWalk(frames, max), for the leak report: as arm64.S's, the frame
// records followed here (libSystem's backtrace costs 70 ns a call).
    .globl _ZeroFrameWalk
    .p2align 2
_ZeroFrameWalk:
    mov     w3, #0
    cmp     w1, #0
    b.le    2f
    str     x30, [x0]
    mov     w3, #1
    mov     x2, x29
1:  cmp     w3, w1
    b.ge    2f
    tst     x2, #15
    b.ne    2f
    ldp     x4, x5, [x2]
    cbz     x5, 2f
    str     x5, [x0, w3, uxtw #3]
    add     w3, w3, #1
    cmp     x4, x2
    b.ls    2f
    sub     x6, x4, x2
    cmp     x6, #0x100000
    b.hi    2f
    mov     x2, x4
    b       1b
2:  mov     w0, w3
    ret

// For Environment.FailFast's trace (ZeroBacktrace is mac/runtime.c's):
// ZeroImageStart and ZeroImageEnd bound this program's code (or a library's:
// ___dso_handle is the image's own header), so the trace prints offsets into
// it and leaves out dyld's frames.

    .globl _ZeroImageStart
    .p2align 2
_ZeroImageStart:
    adrp    x0, ___dso_handle@PAGE
    add     x0, x0, ___dso_handle@PAGEOFF
    ret

    .globl _ZeroImageEnd
    .p2align 2
_ZeroImageEnd:
    adrp    x0, "segment$end$__TEXT"@PAGE
    add     x0, x0, "segment$end$__TEXT"@PAGEOFF
    ret

// For Runtime/Faults.cs: ZeroManagedCode(start, end) stores the bounds of
// the compiled C# code, the __TEXT,__managedcode section, whose ends Mach-O
// linkers name section$start$... and section$end$... (each program or
// library its own).
    .globl _ZeroManagedCode
    .p2align 2
_ZeroManagedCode:
    adrp    x9, "section$start$__TEXT$__managedcode"@PAGE
    add     x9, x9, "section$start$__TEXT$__managedcode"@PAGEOFF
    str     x9, [x0]
    adrp    x9, "section$end$__TEXT$__managedcode"@PAGE
    add     x9, x9, "section$end$__TEXT$__managedcode"@PAGEOFF
    str     x9, [x1]
    ret

// ZeroRootCertificate(previous, data, length), for lib/CryptoX509Chain.cs:
// the system's trusted roots one at a time. X509Chain reads macOS's
// /etc/ssl/cert.pem itself, so here there are none: null.
    .globl _ZeroRootCertificate
    .p2align 2
_ZeroRootCertificate:
    mov     x0, #0
    ret

// fcntl(fd, command, argument), for lib/Sockets.cs. fcntl is variadic, and
// macOS's arm64 passes a variadic function's extra arguments on the stack,
// not in registers as a call from C# does: this moves the third there.
    .text
    .globl _ZeroFcntl
    .p2align 2
_ZeroFcntl:
    sub     sp, sp, #32
    stp     x29, x30, [sp, #16]
    add     x29, sp, #16
    str     x2, [sp]
    bl      _fcntl
    ldp     x29, x30, [sp, #16]
    add     sp, sp, #32
    ret

// ZeroEnviron(), for lib/ProcessNative.cs: the environment as execve takes it.
// A program linked without crt1 has no _environ of its own: libSystem's
// _NSGetEnviron() points at it.
    .text
    .globl _ZeroEnviron
    .p2align 2
_ZeroEnviron:
    stp     x29, x30, [sp, #-16]!
    mov     x29, sp
    bl      __NSGetEnviron
    ldr     x0, [x0]
    ldp     x29, x30, [sp], #16
    ret

// ZeroSpawn, ZeroExitCode and ZeroTerminate start and end programs on Windows
// (win/runtime.c); lib/ProcessNative.cs calls fork and execve here, so these
// only fail (-1).
    .globl _ZeroSpawn
    .globl _ZeroExitCode
    .globl _ZeroTerminate
    .p2align 2
_ZeroSpawn:
_ZeroExitCode:
_ZeroTerminate:
    mov     w0, #-1
    ret
