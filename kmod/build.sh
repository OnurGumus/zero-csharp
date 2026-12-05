#!/usr/bin/env bash
# Builds kmod/zero_hello.ko, a Linux kernel module whose code is C#
# (kmod/Module.cs), for the Debian arm64 kernel in the kmod-build image, and
# boots that kernel in QEMU to load and unload it.
#   1. bflat compiles Module.cs to an object, as for a native library (-c)
#   2. Kbuild links it with shim.c and zerocore's arm64 helpers into a .ko
#   3. QEMU boots the kernel with a busybox initramfs that runs insmod/rmmod
set -euo pipefail
cd "$(dirname "$0")/.."
BF=$(cd "${BFLAT_FORK:-../bflat}" && pwd)/layouts/linux-glibc-arm64
OUT=kmod/out
mkdir -p "$OUT"
docker image inspect kmod-build:1 >/dev/null 2>&1 || docker build --platform linux/arm64 -t kmod-build:1 kmod

docker run --rm --platform linux/arm64 -v "$PWD:/w" -v "$BF:/bflat:ro" -w /w bflat-zero-build:2-arm64 \
    /bflat/bflat build kmod/Module.cs -r bin/BflatLib.dll -r bin/System.Private.CoreLib.dll --stdlib:none \
    --langversion preview --no-reflection -i libc --os linux --arch arm64 --target Shared -c -o "$OUT/Module.o"

cp kmod/shim.c kmod/modstart.S kmod/modstop.S kmod/Kbuild "$OUT/"
# zerocore's arm64 helpers, up to the fiber/libc-facing part the kernel lacks.
sed -n '1,/^\/\/ Fibers (/p' zerocore/native/arm64.S | sed '$d' > "$OUT/zerocore.S"
echo '    .section .note.GNU-stack, "", %progbits' >> "$OUT/zerocore.S"

docker run --rm --platform linux/arm64 -v "$PWD:/w" -w /w/$OUT kmod-build:1 bash -c '
set -e
strip --strip-debug Module.o -o Module_cs.o_shipped
KVER=$(ls /lib/modules | head -1)
echo "savedcmd_Module_cs.o := cp Module_cs.o_shipped Module_cs.o" > .Module_cs.o.cmd
make -C /usr/src/linux-headers-$KVER M=$PWD modules
mkdir -p initramfs/bin initramfs/proc initramfs/sys initramfs/dev
cp /bin/busybox initramfs/bin/
cp zero_hello.ko initramfs/
cat > initramfs/init <<INIT
#!/bin/busybox sh
/bin/busybox --install -s /bin
mount -t proc proc /proc; mount -t sysfs sys /sys; mount -t devtmpfs dev /dev
echo 8 > /proc/sys/kernel/printk
echo "== insmod"; insmod /zero_hello.ko; echo "insmod exit \$?"
lsmod
echo "== rmmod"; rmmod zero_hello; echo "rmmod exit \$?"
dmesg | grep -iE "zero|taint|neon|oops|bug" | tail -20
poweroff -f
INIT
chmod +x initramfs/init
(cd initramfs && find . | cpio -o -H newc --quiet | gzip) > initramfs.gz
cp /boot/vmlinuz-$KVER vmlinuz
'
ls -la "$OUT"/zero_hello.ko

# Boot, load, unload, power off; the kernel log shows what the C# code wrote.
timeout 120 qemu-system-aarch64 -M virt -cpu host -accel hvf -m 1G -nographic -no-reboot \
    -kernel "$OUT/vmlinuz" -initrd "$OUT/initramfs.gz" -append "console=ttyAMA0 rdinit=/init panic=-1 quiet"
