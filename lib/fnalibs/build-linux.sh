#!/usr/bin/env bash
# Builds the libraries in lib/fnalibs/linux-x64 that are made here rather than taken from FNA:
#
#   sdl3       libSDL3.so.0, from the same SDL commit as the Windows SDL3.dll (SDL-3.4.5-d07bd49)
#   freetype   libfreetype.so.6, FreeType 2.14.3, TrueType and CFF outlines only (no zlib, bzip2,
#              PNG, HarfBuzz or Brotli), which is all BitmapFont's Linux rasteriser reads
#
#   lib/fnalibs/build-linux.sh [sdl3|freetype]...    (no names: both)
#
# zig cc links them against glibc 2.31, the Steam Runtime floor FNA's own libraries target, so
# they load on older distributions as well as current ones. A distribution's own build needs that
# distribution's glibc or newer.
#
# Needs zig, cmake, ninja, pkg-config, curl, xz, binutils and, for SDL, the X11, Wayland,
# PipeWire, PulseAudio, ALSA, D-Bus, IBus, udev and Vulkan headers. SDL loads all of those at run
# time, so none is linked. On NixOS:
#   nix-shell -p zig cmake ninja pkg-config curl xz binutils wayland wayland-scanner \
#     wayland-protocols libxkbcommon libdecor libx11 libxcb libxext libxcursor libxi libxfixes \
#     libxrandr libxscrnsaver libxtst pipewire libpulseaudio alsa-lib dbus ibus libdrm mesa \
#     libGL libglvnd vulkan-headers systemd --run lib/fnalibs/build-linux.sh
set -euo pipefail

GLIBC=2.31
SDL_COMMIT=d07bd49a7dccd26e30464c185565531dab19824f
SDL_REVISION=SDL-3.4.5-d07bd49
FT_VERSION=2.14.3
FT_SHA256=36bc4f1cc413335368ee656c42afca65c5a3987e8768cc28cf11ba775e785a5f

here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# CMake takes a compiler path, not a command with arguments
mkdir "$work/bin"
printf '#!/bin/sh\nexec zig cc -target x86_64-linux-gnu.%s ${NIX_CFLAGS_COMPILE:-} "$@"\n' "$GLIBC" > "$work/bin/cc"
printf '#!/bin/sh\nexec zig ar "$@"\n' > "$work/bin/ar"
printf '#!/bin/sh\nexec zig ranlib "$@"\n' > "$work/bin/ranlib"
chmod +x "$work/bin/"*
export ZIG_GLOBAL_CACHE_DIR=$work/zig-cache ZIG_LOCAL_CACHE_DIR=$work/zig-cache

# CMAKE_LINK_DEPENDS_USE_LINKER off: zig's linker crashes on --dependency-file
configure() {   # source dir, build dir, options...
  local src=$1 build=$2; shift 2
  cmake -S "$src" -B "$build" -G Ninja -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_C_COMPILER="$work/bin/cc" -DCMAKE_AR="$work/bin/ar" -DCMAKE_RANLIB="$work/bin/ranlib" \
    -DCMAKE_LINK_DEPENDS_USE_LINKER=OFF "$@" > "$build.cmake.log" || { tail -40 "$build.cmake.log"; exit 1; }
  cmake --build "$build" > "$build.build.log" || { grep -m5 -A8 error "$build.build.log"; exit 1; }
}

# Strip it, refuse it if it would not load where the old one did, and put it in place.
ship() {   # built library, name in linux-x64, what it is
  local lib=$1 name=$2 what=$3 newest
  strip --strip-unneeded -o "$work/$name" "$(readlink -f "$lib")"
  newest=$(objdump -T "$work/$name" | grep -o 'GLIBC_[0-9.]*' | sort -uV | tail -1)
  if [ "$(printf '%s\n' "GLIBC_$GLIBC" "$newest" | sort -V | tail -1)" != "GLIBC_$GLIBC" ]; then
    echo "$name needs $newest, more than glibc $GLIBC" >&2; exit 1
  fi
  if readelf -d "$work/$name" | grep -qE 'RPATH|RUNPATH'; then
    echo "$name has a run path" >&2; exit 1
  fi
  cp "$work/$name" "$here/linux-x64/$name"
  echo "linux-x64/$name: $what, needs up to $newest, needs $(readelf -d "$work/$name" | grep -o 'NEEDED.*' | grep -o '\[.*\]' | tr -d '[]' | tr '\n' ' ')"
}

sdl3() {
  curl -sSfL "https://github.com/libsdl-org/SDL/archive/$SDL_COMMIT.tar.gz" | tar xz -C "$work"
  configure "$work/SDL-$SDL_COMMIT" "$work/sdl" -DSDL_REVISION="$SDL_REVISION" \
    -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_INSTALL=OFF \
    -DSDL_RPATH=OFF -DSDL_X11=ON -DSDL_WAYLAND=ON -DSDL_WAYLAND_LIBDECOR=ON -DSDL_KMSDRM=ON \
    -DSDL_VULKAN=ON -DSDL_OPENGL=ON -DSDL_OPENGLES=ON -DSDL_PIPEWIRE=ON -DSDL_PULSEAUDIO=ON \
    -DSDL_ALSA=ON -DSDL_JACK=OFF -DSDL_SNDIO=OFF -DSDL_DBUS=ON -DSDL_IBUS=ON -DSDL_LIBUDEV=ON \
    -DSDL_HIDAPI=ON -DSDL_LIBURING=OFF
  ship "$work/sdl/libSDL3.so.0" libSDL3.so.0 "$SDL_REVISION"
}

freetype() {
  curl -sSfL -o "$work/ft.tar.xz" "https://download.savannah.gnu.org/releases/freetype/freetype-$FT_VERSION.tar.xz"
  echo "$FT_SHA256  $work/ft.tar.xz" | sha256sum -c --quiet
  tar xJf "$work/ft.tar.xz" -C "$work"
  configure "$work/freetype-$FT_VERSION" "$work/ft" -DBUILD_SHARED_LIBS=ON \
    -DFT_DISABLE_ZLIB=ON -DFT_DISABLE_BZIP2=ON -DFT_DISABLE_PNG=ON -DFT_DISABLE_HARFBUZZ=ON \
    -DFT_DISABLE_BROTLI=ON
  ship "$work/ft/libfreetype.so.6" libfreetype.so.6 "FreeType $FT_VERSION"
}

for what in "${@:-sdl3 freetype}"; do
  for w in $what; do
    case $w in
      sdl3|freetype) $w ;;
      *) echo "unknown: $w (sdl3 or freetype)" >&2; exit 2 ;;
    esac
  done
done
