using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.Mos;
using System.Runtime.Intrinsics.X86;

namespace System.Runtime.InteropServices
{
    // .NET's processors, with zero-csharp's own entries for the RP2350's
    // RISC-V cores and the 6502 family, far from .NET's numbers.
    public enum Architecture
    {
        X86,
        X64,
        Arm,
        Arm64,
        Wasm,
        S390x,
        LoongArch64,
        Armv6,
        Ppc64le,
        RiscV64,
        RiscV32 = 3232,
        Mos6502 = 6502,
    }

    public static class RuntimeInformation
    {
        // The processor the program was compiled for. On x64 and arm64 the
        // compiler knows it: X64.IsSupported and Arm64.IsSupported are
        // constants there, and the rest folds away. The build for WebAssembly,
        // DOS (a 386), the microcontrollers (32-bit Arm or RISC-V) and the Commander X16
        // (a 65C02) is one, so those ask the runtime which system it is
        // (ZeroSystem, as OperatingSystem).
        public static Architecture ProcessArchitecture
        {
            get
            {
                if (X86Base.X64.IsSupported)
                    return Architecture.X64;
                if (ArmBase.Arm64.IsSupported)
                    return Architecture.Arm64;
                if (Mos6502.IsSupported)
                    return Architecture.Mos6502;
                return Platform.ZeroSystem() switch
                {
                    OperatingSystem.Dos => Architecture.X86,
                    OperatingSystem.Microcontroller => Architecture.Arm,
                    OperatingSystem.RiscVMicrocontroller => Architecture.RiscV32,
                    OperatingSystem.CommanderX16 => Architecture.Mos6502,
                    _ => Architecture.Wasm,
                };
            }
        }
    }
}
