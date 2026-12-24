#pragma once

#include "efi.h"

// Stall waits at least as long as requested. A late return, e.g. when the
// host deschedules QEMU, inflates the estimated frequency and makes later
// intervals look too short. Take the shortest sample within a 20 ms budget.
static inline u64 calibrate_tsc(u64 (*counter)(void), Status (*stall)(usize))
{
    enum { sample_us = 5000 };
    u64 shortest = 0;
    for (int i = 0; i < 4; i++) {
        u64 start = counter();
        stall(sample_us);
        u64 ticks = counter() - start;
        if (ticks && (!shortest || ticks < shortest))
            shortest = ticks;
    }
    return shortest * (1000000 / sample_us);
}

// Firmware counts time separately from the processor counter that
// callers use. Round up to a whole tick and honor both clocks.
static inline int stall_elapsed(u32 us, u64 hz, u64 (*counter)(void), Status (*stall)(usize))
{
    u64 minimum = (hz / 1000000) * us + ((hz % 1000000) * us + 999999) / 1000000;
    u64 start = counter();
    if (stall(us) != EFI_SUCCESS)
        return -1;
    u64 elapsed = counter() - start;
    while (elapsed < minimum) {
        if (stall(50) != EFI_SUCCESS)
            return -1;
        u64 next = counter() - start;
        if (next <= elapsed) // A stopped counter must not hang the machine.
            return -1;
        elapsed = next;
    }
    return 0;
}
