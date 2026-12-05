# The kernel to build modules for and boot in QEMU (kmod/build.sh): Debian's
# arm64 kernel with its headers, and busybox for the initramfs.
FROM debian:trixie
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
    linux-image-arm64 linux-headers-arm64 busybox-static make gcc cpio kmod binutils xz-utils zstd && rm -rf /var/lib/apt/lists/*
