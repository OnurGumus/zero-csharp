namespace System
{
    // Which system the program runs on, with .NET's answers. Linux, macOS,
    // Windows and UEFI share one build of zerocore, so it asks when the program
    // runs: ZeroSystem, a function of each target's runtime (native/*.S, the
    // runtime.c files), the number ../lib/FileSystem.cs reads too. A call costs
    // that function's two instructions.
    //
    // What a build of zerocore can't be answers false at build time, so the
    // branch for another system folds away (and its C functions needn't link):
    // in the -d WASM build (WebAssembly, DOS, the microcontrollers, the C64,
    // the X16) the additional WASI define singles out WebAssembly.
    // Windows and UEFI set IsWindows at native build time with a feature
    // switch on the shared -d LLP64 assembly.
    //
    // UEFI, DOS, the microcontrollers, the C64 and the Commander X16 are none
    // of .NET's systems, so every Is* method is false there. The iOS simulator
    // links macOS's routines (native/mac-arm64.S), so it answers as macOS:
    // IsMacOS, not IsIOS.
    // No versions: the *VersionAtLeast methods aren't here.
    public sealed class OperatingSystem
    {
        // ZeroSystem's answers.
        internal const int LinuxX64 = 1;
        internal const int LinuxArm64 = 2;
        internal const int MacOS = 3;
        internal const int Windows = 4;
        internal const int Uefi = 5;
        internal const int Wasi = 6;
        internal const int Dos = 7;
        internal const int Microcontroller = 8;
        internal const int C64 = 9;
        internal const int Android = 10;
        internal const int CommanderX16 = 11;
        internal const int RiscVMicrocontroller = 12;

        private OperatingSystem() { }

        // .NET's names, in any case; "macOS" and "OSX" are the same.
        public static bool IsOSPlatform(string platform)
        {
            ArgumentNullException.ThrowIfNull(platform);
            return Runtime.Platform.ZeroSystem() switch
            {
                LinuxX64 or LinuxArm64 => platform.Equals("LINUX", StringComparison.OrdinalIgnoreCase),
                MacOS => platform.Equals("OSX", StringComparison.OrdinalIgnoreCase)
                    || platform.Equals("MACOS", StringComparison.OrdinalIgnoreCase),
                Windows => platform.Equals("WINDOWS", StringComparison.OrdinalIgnoreCase),
                Wasi => platform.Equals("WASI", StringComparison.OrdinalIgnoreCase),
                Android => platform.Equals("ANDROID", StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

        public static bool IsBrowser() => false;

#if WASI
        public static bool IsWasi() => true;
#else
        public static bool IsWasi() => false;
#endif

        // Not on Android, as in .NET.
#if WASM || LLP64
        public static bool IsLinux() => false;
#else
        public static bool IsLinux()
        {
            int system = Runtime.Platform.ZeroSystem();
            return system == LinuxX64 || system == LinuxArm64;
        }
#endif

        public static bool IsFreeBSD() => false;

#if WASM || LLP64
        public static bool IsAndroid() => false;
#else
        public static bool IsAndroid() => Runtime.Platform.ZeroSystem() == Android;
#endif

        public static bool IsIOS() => false;

#if WASM || LLP64
        public static bool IsMacOS() => false;
#else
        public static bool IsMacOS() => Runtime.Platform.ZeroSystem() == MacOS;
#endif

        public static bool IsMacCatalyst() => false;

        public static bool IsTvOS() => false;

        public static bool IsWatchOS() => false;

#if LLP64
        public static bool IsWindows() => IsWindowsTarget;

        // Windows and UEFI share this IL, but only Windows can link Win32 calls.
        [Diagnostics.CodeAnalysis.FeatureSwitchDefinition("Zero.Platform.Windows")]
        private static bool IsWindowsTarget => Runtime.Platform.ZeroSystem() == Windows;
#else
        public static bool IsWindows() => false;
#endif
    }
}
