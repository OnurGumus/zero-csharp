# The 387 can keep a float result in an 80-bit register until a spill.
# Force a single-precision store and reload before the next use, including
# when the value is returned in ST(0). Changing the x87 precision control
# globally would also reduce the precision of double operations.
#
# Keep the original SSA name on the rounded result. A named temporary
# leaves LLVM's numbering intact. The inlined helper puts the stack slot
# in the function entry block, even for arithmetic inside a loop.
$2 == "=" && $1 ~ /^%/ {
    # Skip fast-math flags and inspect the result type. A vector operand
    # can contain "float" too, as in <float 1.0, float 2.0>.
    field = 4
    while ($field ~ /^(fast|nnan|ninf|nsz|arcp|contract|afn|reassoc)$/)
        field++
    if (($3 ~ /^(fadd|fsub|fmul|fdiv|frem)$/ && $field == "float") ||
        ($3 ~ /^(sitofp|uitofp|fptrunc)$/ && / to float(,|$)/)) {
        result = $1
        tmp = "%zero.raw." ++count
        sub(/%[^ ]+ = /, tmp " = ")
        print
        print "  " result " = call float @zero.round.float(float " tmp ")"
        next
    }
}
{ print }
END {
    if (count) {
        print "define internal float @zero.round.float(float %value) alwaysinline {"
        print "  %slot = alloca float, align 4"
        print "  store volatile float %value, ptr %slot, align 4"
        print "  %rounded = load volatile float, ptr %slot, align 4"
        print "  ret float %rounded"
        print "}"
    }
}
