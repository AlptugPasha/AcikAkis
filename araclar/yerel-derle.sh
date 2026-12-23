#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-only
# couchsubs_native.dll: libchiaki + FFmpeg (LGPL; yalnız H.264/H.265 çözücü ve swscale) + oyun penceresi.
# MSYS2 UCRT64 kabuğunda çalıştırın.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
[ "${MSYSTEM:-}" = UCRT64 ] || { echo "MSYS2 UCRT64 kabuğunda çalıştırın"; exit 1; }
p=mingw-w64-ucrt-x86_64
pacman -S --needed --noconfirm make diffutils tar curl $p-{gcc,cmake,ninja,nasm,pkgconf,python,python-protobuf,python-setuptools,protobuf,openssl,json-c,miniupnpc,libevent,opus,sdl3,libiconv}

version=7.1.2
sha=089bc60fb59d6aecc5d994ff530fd0dcb3ee39aa55867849a2bbc4e555f9c304
mkdir -p "$root/deps"; cd "$root/deps"
if [ ! -f ffmpeg-prefix/lib/libavcodec.a ]; then
  [ -f ffmpeg.tar.xz ] || curl -fL -o ffmpeg.tar.xz "https://ffmpeg.org/releases/ffmpeg-$version.tar.xz"
  echo "$sha *ffmpeg.tar.xz" | sha256sum -c -
  rm -rf ffmpeg-src; mkdir ffmpeg-src; tar -xJf ffmpeg.tar.xz -C ffmpeg-src --strip-components=1
  cd ffmpeg-src
  ./configure --prefix="$root/deps/ffmpeg-prefix" --enable-static --disable-shared --disable-debug --disable-everything \
    --disable-autodetect --enable-w32threads --disable-programs --disable-doc --disable-network --disable-avdevice \
    --disable-avformat --disable-avfilter --disable-swresample --enable-avcodec --enable-avutil --enable-swscale \
    --enable-d3d11va --enable-dxva2 --enable-decoder=h264,hevc --enable-parser=h264,hevc \
    --enable-hwaccel=h264_d3d11va,h264_d3d11va2,hevc_d3d11va,hevc_d3d11va2,h264_dxva2,hevc_dxva2
  make -j"$(nproc)"; make install
fi
cmake -S "$root/windows/native" -B "$root/build/native" -G Ninja -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_PREFIX_PATH="$(cygpath -m /ucrt64)" -DFFMPEG_PREFIX="$(cygpath -m "$root/deps/ffmpeg-prefix")" -DBUILD_TESTING=OFF
ninja -C "$root/build/native"
mkdir -p "$root/windows/native/bin"
cp "$root/build/native/couchsubs_native.dll" "$root/windows/native/bin/"
echo "Hazır: windows/native/bin/couchsubs_native.dll"
