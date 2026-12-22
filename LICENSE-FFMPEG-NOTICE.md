# FFmpeg License Notice

`MultiScreenRecorder` bundles `ffmpeg.exe` from the **Gyan.dev `ffmpeg-9.1-full_build`** release (compiled with `--enable-gpl --enable-version3`, including `libx264`).

## License obligations (GPLv3)
- `MultiScreenRecorder.exe` invokes `ffmpeg.exe` as a **separate external process** (command-line tool), without linking FFmpeg libraries into the .NET binary.
- When redistributing `ffmpeg.exe` inside the installer, you **must**:
  1. Include the exact `LICENSE` (GPLv3) and `README.txt` files from that FFmpeg build alongside `ffmpeg.exe`.
  2. Provide access to (or a written offer for) the corresponding source code of that exact FFmpeg build (`9.1-full_build` from https://www.gyan.dev/ffmpeg/builds/ and https://ffmpeg.org/download.html).
  3. Preserve all copyright and license notices.
