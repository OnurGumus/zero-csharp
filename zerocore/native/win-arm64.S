// arm64.S for Windows' arm64 calling convention, as a COFF object (Windows
// and UEFI programs use it). For the registers the routines pass and use it
// agrees with Linux's, and they are the same, without the ELF-only directives,
// except where Windows asks for more: the fiber switch swaps the thread's stack
// bounds in its environment block (x18), and the fiber and catch frames keep
// FPCR. Don't copy a change from arm64.S over those parts.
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
    .global RhpAssignRefArm64
    .global RhpCheckedAssignRefArm64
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
    .global RhpInitialDynamicInterfaceDispatch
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

// Fibers (../lib/Fibers.cs): switching from one stack to another, as in
// arm64.S. Windows also keeps each thread's stack bounds in its thread
// environment block (x18 points at it: [x18, #8] the top, [x18, #16] the
// lowest committed address, [x18, #0x1478] the bottom of the allocation, as
// on x64), which code compiled for Windows checks (see win-x64.S). So the
// switch swaps them with the stack. UEFI has no such block, and efi/'s build
// defines ZERO_UEFI to leave them out. The floating-point control register's
// rounding and flush-to-zero settings are the callee's to keep on Windows (as
// mxcsr is on x64), so each fiber has its own.
//
// The frame, from the saved stack pointer up (192 bytes):
//   0    x19-x28, x29, x30
//   96   d8-d15
//   160  stack top, 168 stack limit, 176 allocation bottom (Windows only)
//   184  fpcr (0 for a new fiber: round to nearest, no flush to zero)
// x0: where to store this stack's pointer
// x1: the stack pointer to resume
    .globl ZeroFiberSwitch
ZeroFiberSwitch:
    sub     sp, sp, #192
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
    mrs     x9, fpcr
    str     x9, [sp, #184]
#ifndef ZERO_UEFI
    ldp     x9, x10, [x18, #8]
    stp     x9, x10, [sp, #160]
    add     x11, x18, #0x1000
    ldr     x9, [x11, #0x478]
    str     x9, [sp, #176]
#endif
    mov     x9, sp
    str     x9, [x0]
    mov     sp, x1
#ifndef ZERO_UEFI
    ldp     x9, x10, [sp, #160]
    stp     x9, x10, [x18, #8]
    ldr     x9, [sp, #176]
    add     x11, x18, #0x1000
    str     x9, [x11, #0x478]
#endif
    ldr     x9, [sp, #184]
    msr     fpcr, x9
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
    add     sp, sp, #192
    ret

// Prepares a new stack so that switching to it calls entry(argument) there:
// the frame ZeroFiberSwitch would have left, returning to ZeroFiberStart.
// x0: the stack's top; x1: its bottom (above the guard page); x2: entry;
// x3: argument
// x0 on return: the stack pointer to give ZeroFiberSwitch
    .globl ZeroFiberInit
ZeroFiberInit:
    and     x0, x0, #0xfffffffffffffff0
    mov     x10, x0
    sub     x0, x0, #192
    mov     x9, x0
1:
    stp     xzr, xzr, [x9], #16
    cmp     x9, x10
    b.ne    1b
    stp     x3, x2, [x0]            // x19: argument, x20: entry
    adr     x9, ZeroFiberStart
    str     x9, [x0, #88]           // x30: where the switch returns to
    stp     x10, x1, [x0, #160]     // stack top; limit: all of it is committed
    str     x1, [x0, #176]          // allocation bottom
    ret

// sp is the stack's top here, 16-byte aligned.
// The entry never returns: it switches away for good.
ZeroFiberStart:
    mov     x0, x19
    blr     x20
    brk     #1

// Catch.Run (../Runtime/Catch.cs): ZeroCatchCall saves what ZeroFiberSwitch
// does, except the stack bounds (the stack stays the same one): x19-x30 and
// d8-d15 at 0 to 159, FPCR at 160 (176 bytes). It stores its stack pointer in
// *x0 and calls x1(x2). When the callback returns, or a throw inside it calls
// ZeroCatchJump with that stack pointer, the frame comes back and
// ZeroCatchCall returns.
// x0: where to store the frame's stack pointer; x1: callback; x2: its argument
    .globl ZeroCatchCall
ZeroCatchCall:
    sub     sp, sp, #176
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
    mrs     x9, fpcr
    str     x9, [sp, #160]
    mov     x9, sp
    str     x9, [x0]
    mov     x0, x2
    blr     x1
    mov     x0, sp

// x0: the stack pointer ZeroCatchCall stored
    .globl ZeroCatchJump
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
    ldr     x9, [sp, #160]
    msr     fpcr, x9
    add     sp, sp, #176
    ret

// Which system this is, for lib/FileSystem.cs: 4 on Windows and 5 on UEFI, with efi/'s build defining ZERO_UEFI. (1 Linux x64,
// 2 Linux arm64, 3 macOS, 4 Windows, 5 UEFI, 6 WebAssembly, 7 DOS,
// 8 a microcontroller, 9 the Commodore 64.)
    .text
    .globl ZeroSystem
ZeroSystem:
#ifdef ZERO_UEFI
    mov     w0, #5
#else
    mov     w0, #4
#endif
    ret

// ZeroFrameWalk(frames, max), for the leak report (zerocore's LeakReport):
// arm64.S's frame-record walk, as Windows' arm64 code keeps the same
// records (x29: the caller's record, then the return address). Windows' own
// walker, RtlCaptureStackBackTrace, found no frames in C# code here, and it
// reads the unwind tables. UEFI has none (efi/runtime.c: 0 frames).
#ifndef ZERO_UEFI
    .text
    .globl ZeroFrameWalk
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
#endif
