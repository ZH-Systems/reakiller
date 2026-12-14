# Experimental lossless JPEG TIFF recovery

FFmpeg is discovered in the administrator-managed directory `C:\Program Files\Transflux\tools\ffmpeg`, following the same general approach as Ghostscript. It is not bundled or downloaded automatically. Use a reviewed Windows x64 standalone FFmpeg build and retain its applicable licensing notices. An administrator must place both files in the protected directory:

- `ffmpeg.exe`
- `ffmpeg.exe.sha256` (plain 64-character SHA-256, obtained from independent approval of the exact executable)

Do not generate an approval hash from an unreviewed download. Keep the directory administrator-writable only. No PATH search or reparse points are accepted.

In Transflux, open Advanced settings, click Check FFmpeg, and enable the experimental recovery checkbox after fidelity validation. The desktop passes the opt-in to the conversion subprocess. CLI-only users can set TRANSFLUX_ENABLE_SOF3_RECOVERY=1. No path or checksum environment variables are required.

Do not enable for production until comparison with an independently trusted source viewer confirms colour interpretation and pixel fidelity. FFmpeg exposes SOF3 three-component samples as RGB/BGR while TIFF declares YCbCr; output may require additional interpretation. Only the observed single-page, single-strip, 8-bit, three-component, top-left layout is accepted. Unsupported layouts fail unchanged. Original files are retained. Temporary decoder files are deleted on normal completion or handled exceptions; abrupt process termination may leave them behind. Windows job limits are not a filesystem or network sandbox.

Re-run with overwrite disabled after validating the candidate. Existing outputs are not overwritten; the pipeline still decodes before checking output existence.

Bundling in the MSI requires review of a specific build, dependency inventory, license compliance, and the existing release gates.
