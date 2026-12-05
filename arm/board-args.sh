# Sourced by arm/board.sh and arm/wokwi.sh: a board has no command line, so
# the arguments go into a copy of the program, in the 256-byte slot
# arm/rp2350.c reads at startup.
#
# with_arguments FILE OUT ARG...  copies FILE (a .uf2 or .elf) to OUT with ARG...
#                                 in its slot: byte 16 the count, then each
#                                 argument and a zero byte.
with_arguments() {
    local file=$1 out=$2
    shift 2
    perl -e '
        my ($file, $out, @args) = @ARGV;
        my $magic = "ZERO-ARGUMENTS:1";
        my $empty = $magic . ("\0" x 240);
        open(my $in, "<:raw", $file) or die "$file: $!\n";
        my $data = do { local $/; <$in> };
        my $found = () = $data =~ /\Q$empty\E/g;
        die "$file has no empty argument slot: rebuild it (./build.sh --pico2)\n"
            unless $found == 1;
        die "at most 8 arguments\n" if @args > 8;
        my $slot = $magic . chr(scalar @args) . join("", map { "$_\0" } @args);
        die "the arguments take more than 239 bytes\n" if length($slot) > 256;
        $slot .= "\0" x (256 - length($slot));
        $data =~ s/\Q$empty\E/$slot/;
        open(my $o, ">:raw", $out) or die "$out: $!\n";
        print $o $data;
    ' "$file" "$out" "$@"
}
