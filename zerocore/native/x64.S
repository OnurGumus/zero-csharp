// Storing an object reference, as x64 code compiled by bflat does it.
//
// A garbage collector needs to know about every such store, so the compiler
// routes them through these functions, which must leave every register alone
// except the ones noted. That contract is why they're in assembly. Without a
// garbage collector they only have to do the store.
//
// (Comments after an instruction start with # here: this assembler only takes
// // at the start of a line.)

    .intel_syntax noprefix
    .text

// rdi: address to store to
// rsi: the object reference
    .global RhpAssignRef
    .global RhpCheckedAssignRef
    .type RhpAssignRef, @function
    .type RhpCheckedAssignRef, @function
RhpAssignRef:
RhpCheckedAssignRef:
    mov     [rdi], rsi
    ret

// Copying a reference from one place to another (struct copies).
// rdi: address to store to (advanced by 8 on return)
// rsi: address to load from (advanced by 8 on return)
// rcx: scratch
    .global RhpByRefAssignRef
    .type RhpByRefAssignRef, @function
RhpByRefAssignRef:
    mov     rcx, [rsi]
    mov     [rdi], rcx
    add     rdi, 8
    add     rsi, 8
    ret

// Calling an interface method on an object whose type isn't known at build
// time (see Runtime/InterfaceDispatch.cs). The call arrives here with the
// method's own arguments in place, plus:
// rdi: the object
// r11: the call site's dispatch cell
//
// Fast path: after its first call, the cell's second word points at a cache
// of four entries, each a class and the method it resolved to. If the object's
// class is among them, jump. rax and r10 are free to use here.
//
// The whole stub, fast and slow path, is in a section of its own, which lld
// drops (--gc-sections) from a program that makes no interface call. Its slow
// path calls RhpResolveInterfaceMethod, which the bflat fork compiles in only
// for programs that make interface calls (export-roots-on-demand; without this
// section, a program with no interface call fails to link). ELF only: lld-link and
// ld64 report undefined names even in what they drop, so the fork keeps the
// resolver on PE and Mach-O. The stub stays last in its section: the .text
// below ends it.
    .section .text.RhpInitialDynamicInterfaceDispatch, "ax", @progbits
    .p2align 4
    .global RhpInitialDynamicInterfaceDispatch
    .type RhpInitialDynamicInterfaceDispatch, @function
RhpInitialDynamicInterfaceDispatch:
    test    rdi, rdi
    jz      1f                      # null: let the slow path report it
    mov     r10, [r11 + 8]
    test    r10b, 3
    jnz     1f                      # not a cache pointer yet
    mov     rax, [rdi]              # the object's class
    cmp     rax, [r10]
    je      2f
    add     r10, 16                 # next entry
    cmp     rax, [r10]
    je      2f
    add     r10, 16
    cmp     rax, [r10]
    je      2f
    add     r10, 16
    cmp     rax, [r10]
    jne     1f
2:
    mov     r10, [r10 + 8]
    test    r10, r10
    jz      1f                      # entry claimed but not filled in yet
    jmp     r10

// Slow path: find the method, put every argument register back, and jump to
// it. 200 bytes: 8 integer registers, 8 vector registers, and 8 to keep the
// stack 16-byte aligned for the call.
1:
    sub     rsp, 200
    mov     [rsp], rdi
    mov     [rsp + 8], rsi
    mov     [rsp + 16], rdx
    mov     [rsp + 24], rcx
    mov     [rsp + 32], r8
    mov     [rsp + 40], r9
    mov     [rsp + 48], rax
    mov     [rsp + 56], r10
    movups  [rsp + 64], xmm0
    movups  [rsp + 80], xmm1
    movups  [rsp + 96], xmm2
    movups  [rsp + 112], xmm3
    movups  [rsp + 128], xmm4
    movups  [rsp + 144], xmm5
    movups  [rsp + 160], xmm6
    movups  [rsp + 176], xmm7
    mov     rsi, r11
    call    RhpResolveInterfaceMethod
    mov     r11, rax
    mov     rdi, [rsp]
    mov     rsi, [rsp + 8]
    mov     rdx, [rsp + 16]
    mov     rcx, [rsp + 24]
    mov     r8, [rsp + 32]
    mov     r9, [rsp + 40]
    mov     rax, [rsp + 48]
    mov     r10, [rsp + 56]
    movups  xmm0, [rsp + 64]
    movups  xmm1, [rsp + 80]
    movups  xmm2, [rsp + 96]
    movups  xmm3, [rsp + 112]
    movups  xmm4, [rsp + 128]
    movups  xmm5, [rsp + 144]
    movups  xmm6, [rsp + 160]
    movups  xmm7, [rsp + 176]
    add     rsp, 200
    jmp     r11

// RhpStackProbe: the compiler calls it in the prolog of a function whose
// frame is larger than a few pages, to touch each page in turn so the stack
// grows into them in order (the guard page below the stack is hit before
// anything past it). As in .NET's runtime for Linux, it moves rsp down as it
// goes: Linux refuses to grow the stack for an access far below rsp.
// r11: the lowest address of the frame being allocated (kept)
// rsp: somewhere on the last page already touched
// This .text ends RhpInitialDynamicInterfaceDispatch's section.
    .text
    .globl RhpStackProbe
RhpStackProbe:
    push    rbp
    mov     rbp, rsp
    and     rsp, -4096              # the start of the last page touched
4:
    sub     rsp, 4096
    test    dword ptr [rsp], eax    # touch the next page down
    cmp     rsp, r11
    jg      4b
    mov     rsp, rbp
    pop     rbp
    ret

// Fibers (../lib/Fibers.cs): switching from one stack to another.
//
// ZeroFiberSwitch saves what a function must keep for its caller (the
// callee-saved registers, and the SSE and x87 control words) on the current
// stack, stores the stack pointer in *rdi, and resumes the stack rsi points
// at, which an earlier switch, or ZeroFiberInit, left the same way.
// rdi: where to store this stack's pointer
// rsi: the stack pointer to resume
    .global ZeroFiberSwitch
    .type ZeroFiberSwitch, @function
ZeroFiberSwitch:
    push    rbp
    push    rbx
    push    r12
    push    r13
    push    r14
    push    r15
    sub     rsp, 8
    stmxcsr [rsp]
    fnstcw  [rsp + 4]
    mov     [rdi], rsp
    mov     rsp, rsi
    ldmxcsr [rsp]
    fldcw   [rsp + 4]
    add     rsp, 8
    pop     r15
    pop     r14
    pop     r13
    pop     r12
    pop     rbx
    pop     rbp
    ret

// Prepares a new stack so that switching to it calls entry(argument) there:
// the frame ZeroFiberSwitch would have left, returning to ZeroFiberStart.
// rdi: the stack's top; rsi: its bottom (unused here: see win-x64.S);
// rdx: entry; rcx: argument
// rax: the stack pointer to give ZeroFiberSwitch
    .global ZeroFiberInit
    .type ZeroFiberInit, @function
ZeroFiberInit:
    and     rdi, -16
    lea     rax, [rdi - 64]
    mov     dword ptr [rax], 0x1F80     # mxcsr: the default
    mov     dword ptr [rax + 4], 0x037F # x87 control word: the default
    mov     qword ptr [rax + 8], 0      # r15
    mov     qword ptr [rax + 16], 0     # r14
    mov     [rax + 24], rdx             # r13: entry
    mov     [rax + 32], rcx             # r12: argument
    mov     qword ptr [rax + 40], 0     # rbx
    mov     qword ptr [rax + 48], 0     # rbp
    lea     rdx, [rip + ZeroFiberStart]
    mov     [rax + 56], rdx             # where the switch returns to
    ret

// rsp is the stack's top here, 16-byte aligned, as a call needs.
// The entry never returns: it switches away for good.
ZeroFiberStart:
    mov     rdi, r12
    call    r13
    ud2

// Catch.Run (../Runtime/Catch.cs): ZeroCatchCall saves the same frame as
// ZeroFiberSwitch, stores its stack pointer in *rdi and calls rsi(rdx). When
// the callback returns, or a throw inside it calls ZeroCatchJump with that
// stack pointer, the frame comes back and ZeroCatchCall returns.
// rdi: where to store the frame's stack pointer; rsi: callback; rdx: argument
    .global ZeroCatchCall
    .type ZeroCatchCall, @function
ZeroCatchCall:
    push    rbp
    push    rbx
    push    r12
    push    r13
    push    r14
    push    r15
    sub     rsp, 8
    stmxcsr [rsp]
    fnstcw  [rsp + 4]
    mov     [rdi], rsp
    mov     rdi, rdx
    call    rsi
    mov     rdi, rsp

# rdi: the stack pointer ZeroCatchCall stored
    .global ZeroCatchJump
    .type ZeroCatchJump, @function
ZeroCatchJump:
    mov     rsp, rdi
    ldmxcsr [rsp]
    fldcw   [rsp + 4]
    add     rsp, 8
    pop     r15
    pop     r14
    pop     r13
    pop     r12
    pop     rbx
    pop     rbp
    ret


// Which system this is, for lib/FileSystem.cs: 1, Linux on x64. (1 Linux x64,
// 2 Linux arm64, 3 macOS, 4 Windows, 5 UEFI, 6 WebAssembly, 7 DOS,
// 8 a microcontroller, 9 the Commodore 64.)
    .text
    .global ZeroSystem
    .type ZeroSystem, @function
ZeroSystem:
    mov     eax, 1
    ret

// For Environment.FailFast's trace: ZeroBacktrace(frames, max) fills frames
// with the return addresses of the calls the thread is in, innermost first,
// and returns how many (glibc's backtrace, which follows .eh_frame, so it
// also walks the methods that keep no frame pointer). ZeroImageStart and
// ZeroImageEnd bound this program (or library), so the trace prints offsets
// into it and leaves out the C library's frames.
//
// ZeroFrameWalk (for the leak report) needs the same walk, as many x64
// methods keep no frame pointer. With musl there is no backtrace. Return
// zero frames in that case. Keep the weak import out of programs that
// use neither walk.
    .section .text.ZeroBacktrace, "ax", @progbits
    .weak backtrace
    .global ZeroBacktrace
    .type ZeroBacktrace, @function
    .global ZeroFrameWalk
    .type ZeroFrameWalk, @function
ZeroBacktrace:
ZeroFrameWalk:
    mov     rax, qword ptr [rip + backtrace@GOTPCREL]
    test    rax, rax
    jz      1f
    jmp     rax
1:  ret

    .text
    .hidden __ehdr_start
    .global ZeroImageStart
    .type ZeroImageStart, @function
ZeroImageStart:
    lea     rax, [rip + __ehdr_start]
    ret

    .hidden _end
    .global ZeroImageEnd
    .type ZeroImageEnd, @function
ZeroImageEnd:
    lea     rax, [rip + _end]
    ret

// For Runtime/Faults.cs: ZeroManagedCode(start, end) stores the bounds of
// the compiled C# code, the __managedcode section, whose ends the linker
// names (each program or library its own).
    .hidden __start___managedcode
    .hidden __stop___managedcode
    .global ZeroManagedCode
    .type ZeroManagedCode, @function
ZeroManagedCode:
    lea     rax, [rip + __start___managedcode]
    mov     [rdi], rax
    lea     rax, [rip + __stop___managedcode]
    mov     [rsi], rax
    ret

// ZeroRootCertificate(previous, data, length), for lib/CryptoX509Chain.cs:
// the system's trusted roots one at a time. Linux keeps them in a PEM bundle,
// which X509Chain reads itself, so here there are none: null.
    .global ZeroRootCertificate
    .type ZeroRootCertificate, @function
ZeroRootCertificate:
    xor     eax, eax
    ret

// fcntl(fd, command, argument), for lib/Sockets.cs. fcntl is variadic; on
// Linux a variadic call passes its arguments as any other does, so this only
// says no vector registers carry arguments (al = 0) and jumps.
    .text
    .global ZeroFcntl
    .type ZeroFcntl, @function
ZeroFcntl:
    xor     eax, eax
    jmp     fcntl@PLT

// ZeroEnviron(), for lib/ProcessNative.cs: the environment as execve takes it
// (environ, through the GOT).
    .text
    .global ZeroEnviron
    .type ZeroEnviron, @function
ZeroEnviron:
    mov     rax, qword ptr [rip + environ@GOTPCREL]
    mov     rax, qword ptr [rax]
    ret

// ZeroSpawn, ZeroExitCode and ZeroTerminate start and end programs on Windows
// (win/runtime.c); lib/ProcessNative.cs calls fork and execve here, so these
// only fail (-1).
    .global ZeroSpawn
    .type ZeroSpawn, @function
    .global ZeroExitCode
    .type ZeroExitCode, @function
    .global ZeroTerminate
    .type ZeroTerminate, @function
ZeroSpawn:
ZeroExitCode:
ZeroTerminate:
    mov     eax, -1
    ret

    .section .note.GNU-stack, "", @progbits
