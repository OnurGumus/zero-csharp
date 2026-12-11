/* Linker script for Linux programs built without the crash trace, and for
   every arm64 one: leaves out the unwind tables. Zero mode never unwinds the
   stack (Catch.Run jumps back, a throw with nothing to catch it fails fast),
   so only the crash trace reads them, through backtrace(), and only on x64:
   arm64's follows frame records (zerocore/native/arm64.S's ZeroBacktrace).
   That is 15 to 20% of a program, plus the .dotnet_eh_table ILC writes
   for them and the compilers' .comment notes.
   lld drops the .eh_frame of every input, not just bflat's object (it can't
   pick one file's), so a program that links a C library keeps them
   (Sdk.targets, _ZeroNoUnwindTables). INSERT keeps lld's own layout for
   everything else. Used by build.sh and by the SDK. */
SECTIONS
{
  /DISCARD/ : { *(.eh_frame) *(.dotnet_eh_table) *(.comment) }
}
INSERT AFTER .text;
