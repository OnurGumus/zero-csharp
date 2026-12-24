// Exercise the x64 clock with a simulated 2.5 GHz counter. QEMU cannot
// reliably reproduce a scheduling delay during a specific firmware call.
#include <stdio.h>
#include "../efi/tsc.h"

static u64 ticks, requested;
static int calls, late_call;

static u64 counter(void)
{
    return ticks;
}

static Status stall(usize us)
{
    requested += us;
    if (++calls == late_call)
        us += 5000;
    ticks += us * 2500;
    return EFI_SUCCESS;
}

static Status stopped(usize us)
{
    calls++;
    return EFI_SUCCESS;
}

int main(void)
{
    // First run without a delay, then delay each call in turn.
    for (late_call = 0; late_call <= 4; late_call++) {
        calls = 0;
        requested = 0;
        u64 hz = calibrate_tsc(counter, stall);
        if (hz != 2500000000ULL || requested != 20000) {
            printf("FAIL UEFI clock (late call %d, %llu Hz, %llu us requested)\n",
                   late_call, hz, requested);
            return 1;
        }
    }
    // The rate measured during calibration was 10% too high. Start
    // close to a wrap and require another 2 ms on the firmware clock.
    ticks = (u64)-100;
    late_call = 0;
    calls = requested = 0;
    if (stall_elapsed(20000, 2750000000ULL, counter, stall) || requested != 22000)
        return 1;
    calls = 0;
    if (stall_elapsed(20000, 2500000000ULL, counter, stall) || calls != 1)
        return 1;
    calls = 0;
    if (stall_elapsed(20000, 2500000000ULL, counter, stopped) != -1 || calls != 2)
        return 1;
    puts("PASS UEFI clock calibration");
    return 0;
}
