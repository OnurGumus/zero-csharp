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
    .global RhpAssignRefArm64
    .global RhpCheckedAssignRefArm64
    .type RhpAssignRefArm64, %function
    .type RhpCheckedAssignRefArm64, %function
RhpAssignRefArm64:
RhpCheckedAssignRefArm64:
    stlr    x15, [x14]
    add     x14, x14, #8
    ret

// Copying a reference from one place to another (struct copies).
// x13: address to load from (advanced by 8 on return)
// x14: address to store to (advanced by 8 on return)
// x15: scratch
    .global RhpByRefAssignRefArm64
    .type RhpByRefAssignRefArm64, %function
RhpByRefAssignRefArm64:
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
//
// The whole stub, fast and slow path, is in a section of its own, which lld
// drops (--gc-sections) from a program that makes no interface call. Its slow
// path calls RhpResolveInterfaceMethod, which the bflat fork compiles in only
// for programs that make interface calls (export-roots-on-demand; without this
// section, a program with no interface call fails to link). ELF only: lld-link and
// ld64 report undefined names even in what they drop, so the fork keeps the
// resolver on PE and Mach-O. The stub stays last in its section: the .text
// below ends it.
    .section .text.RhpInitialDynamicInterfaceDispatch, "ax", %progbits
    .p2align 2
    .global RhpInitialDynamicInterfaceDispatch
    .type RhpInitialDynamicInterfaceDispatch, %function
RhpInitialDynamicInterfaceDispatch:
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
    bl      RhpResolveInterfaceMethod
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
// This .text ends RhpInitialDynamicInterfaceDispatch's section.
    .text
    .globl ZeroFiberSwitch
    .type ZeroFiberSwitch, %function
ZeroFiberSwitch:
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
    .globl ZeroFiberInit
    .type ZeroFiberInit, %function
ZeroFiberInit:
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
    .globl ZeroCatchCall
    .type ZeroCatchCall, %function
ZeroCatchCall:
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
    .globl ZeroCatchJump
    .type ZeroCatchJump, %function
ZeroCatchJump:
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


// Which system this is, for lib/FileSystem.cs: 2, Linux on arm64. (1 Linux x64,
// 2 Linux arm64, 3 macOS, 4 Windows, 5 UEFI, 6 WebAssembly, 7 DOS,
// 8 a microcontroller, 9 the Commodore 64, 10 Android.) Weak: Android
// programs link android/runtime.c, whose ZeroSystem says 10.
    .text
    .weak ZeroSystem
    .type ZeroSystem, %function
ZeroSystem:
    mov     w0, #2
    ret

// For Environment.FailFast's trace, a caught exception's and the allocation
// report: ZeroBacktrace(frames, max) fills frames with the return addresses
// of the calls the thread is in, innermost first, and returns how many.
// ZeroImageStart and ZeroImageEnd bound this program (or library), so the
// trace prints offsets into it and leaves out the C library's frames.
//
// It follows the frame records, as ZeroFrameWalk below does, instead of
// glibc's backtrace, which reads .eh_frame: so a program with the trace
// leaves the unwind tables out (no-unwind-tables.ld), 15 to 20% of it. Every
// function C# and zerocore are compiled into keeps a record, two words: the
// caller's record, then the return address. But a C function may leave
// anything in x29 (a C library calling back; a fault in memmove, whose
// thrower Faults.cs calls with memmove's x29), and this can run while the
// program is failing, so no record is read before it is known readable:
// process_vm_readv on our own process answers that with an error instead
// of a fault (as android/runtime.c's walk does). Where a seccomp filter
// refuses the call (any error but EFAULT), the walk goes on without it,
// with only the checks below, as ZeroFrameWalk's: a trace that long rather
// than one frame, at the risk of a fault in the rare stack a C function
// left a wild x29 in. Records lie close together on the stack,
// so one check covers every record in the same 4 KB page: a trace costs a
// system call or two. A record must also be 16-byte aligned (so its two
// words share a page) and at most 1 MB above the one before. Raw system
// calls change only x0, and no errno. Weak: Android programs link
// android/runtime.c's, the same walk in C.
    .weak ZeroBacktrace
    .type ZeroBacktrace, %function
ZeroBacktrace:
    sub     sp, sp, #48             // 16 bytes to copy into, two iovecs
    mov     x9, x0                  // frames
    mov     w10, w1                 // max
    mov     w16, #0                 // count
    cmp     w10, #0
    b.le    9f
    str     x30, [x9]               // the caller's own place first
    mov     w16, #1
    mov     x15, x29                // the caller's record
    mov     x13, #0                 // the process id, once needed
    mov     x14, #1                 // the page last found readable (none)
    mov     w12, #0                 // 1: process_vm_readv refused, no checks
1:  cmp     w16, w10
    b.ge    9f
    tst     x15, #15
    b.ne    9f
    and     x11, x15, #~0xFFF
    cmp     x11, x14
    b.eq    3f
    cbnz    w12, 3f
    cbnz    x13, 2f
    mov     x8, #172                // getpid
    svc     #0
    mov     x13, x0
2:  mov     x5, #16
    mov     x4, sp
    stp     x4, x5, [sp, #16]       // local: 16 bytes at sp
    stp     x15, x5, [sp, #32]      // remote: the record
    mov     x0, x13
    add     x1, sp, #16
    mov     x2, #1
    add     x3, sp, #32
    mov     x4, #1
    mov     x5, #0
    mov     x8, #270                // process_vm_readv
    svc     #0
    cmp     x0, #16
    b.eq    4f
    cmn     x0, #14                 // -EFAULT: the record isn't readable
    b.eq    9f
    tbz     x0, #63, 9f             // a short read
    mov     w12, #1                 // refused (EPERM, ENOSYS, ...)
    b       3f
4:  mov     x14, x11
3:  ldp     x4, x5, [x15]           // the next record, the return address
    cbz     x5, 9f
    str     x5, [x9, w16, uxtw #3]
    add     w16, w16, #1
    cmp     x4, x15
    b.ls    9f
    sub     x6, x4, x15
    cmp     x6, #0x100000
    b.hi    9f
    mov     x15, x4
    b       1b
9:  mov     w0, w16
    add     sp, sp, #48
    ret

// ZeroFrameWalk(frames, max), for the leak report (zerocore's LeakReport),
// which walks the stack on every allocation it lists: the same, fast. Every
// arm64 function C# and zerocore are compiled into keeps a frame record, two
// words, the caller's record and the return address, so following them
// costs a load a frame (glibc's backtrace reads .eh_frame: 1.7 us for 12
// frames). Called from C#, whose records lead up to main; the walk stops at
// a record that isn't 16-byte aligned, isn't above the one before, is more
// than 1 MB above it, or holds no return address. Linux and Android.
    .global ZeroFrameWalk
    .type ZeroFrameWalk, %function
ZeroFrameWalk:
    mov     w3, #0                  // count
    cmp     w1, #0
    b.le    2f
    str     x30, [x0]               // the caller's own place first
    mov     w3, #1
    mov     x2, x29                 // the caller's record
1:  cmp     w3, w1
    b.ge    2f
    tst     x2, #15
    b.ne    2f
    ldp     x4, x5, [x2]            // the next record, the return address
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

    .hidden __ehdr_start
    .global ZeroImageStart
    .type ZeroImageStart, %function
ZeroImageStart:
    adrp    x0, __ehdr_start
    add     x0, x0, :lo12:__ehdr_start
    ret

    .hidden _end
    .global ZeroImageEnd
    .type ZeroImageEnd, %function
ZeroImageEnd:
    adrp    x0, _end
    add     x0, x0, :lo12:_end
    ret

// For Runtime/Faults.cs: ZeroManagedCode(start, end) stores the bounds of
// the compiled C# code, the __managedcode section, whose ends the linker
// names (each program or library its own).
    .hidden __start___managedcode
    .hidden __stop___managedcode
    .global ZeroManagedCode
    .type ZeroManagedCode, %function
ZeroManagedCode:
    adrp    x9, __start___managedcode
    add     x9, x9, :lo12:__start___managedcode
    str     x9, [x0]
    adrp    x9, __stop___managedcode
    add     x9, x9, :lo12:__stop___managedcode
    str     x9, [x1]
    ret

// ZeroRootCertificate(previous, data, length), for lib/CryptoX509Chain.cs:
// the system's trusted roots one at a time. Linux and Android keep them in
// files, which X509Chain reads itself, so here there are none: null.
    .global ZeroRootCertificate
    .type ZeroRootCertificate, %function
ZeroRootCertificate:
    mov     x0, #0
    ret

// fcntl(fd, command, argument), for lib/Sockets.cs. fcntl is variadic; on
// Linux a variadic call passes its arguments as any other does.
    .text
    .globl ZeroFcntl
    .type ZeroFcntl, %function
ZeroFcntl:
    b       fcntl

// ZeroEnviron(), for lib/ProcessNative.cs: the environment as execve takes it
// (environ, through the GOT).
    .text
    .globl ZeroEnviron
    .type ZeroEnviron, %function
ZeroEnviron:
    adrp    x0, :got:environ
    ldr     x0, [x0, :got_lo12:environ]
    ldr     x0, [x0]
    ret

// ZeroSpawn, ZeroExitCode and ZeroTerminate start and end programs on Windows
// (win/runtime.c); lib/ProcessNative.cs calls fork and execve here, so these
// only fail (-1).
    .globl ZeroSpawn
    .type ZeroSpawn, %function
    .globl ZeroExitCode
    .type ZeroExitCode, %function
    .globl ZeroTerminate
    .type ZeroTerminate, %function
ZeroSpawn:
ZeroExitCode:
ZeroTerminate:
    mov     w0, #-1
    ret

    .section .note.GNU-stack, "", %progbits
