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
