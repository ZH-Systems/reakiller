# Experimental lossless JPEG TIFF recovery

The SOF3 fallback is opt-in until clinical colour fidelity is verified. It requires a reviewed, locally installed FFmpeg executable. No executable is downloaded, bundled or discovered on PATH.

With Transflux closed, configure the following environment variables for the process that launches it (PowerShell example):

```powershell
$env:TRANSFLUX_FFMPEG_PATH = 'C:\ApprovedTools\ffmpeg.exe'
$env:TRANSFLUX_FFMPEG_SHA256 = '<independently approved SHA256>'
$env:TRANSFLUX_ENABLE_SOF3_RECOVERY = '1'
& 'C:\Program Files\Transflux\Transflux.Desktop.exe'
```

Do not enable for production until comparison with an independently trusted source viewer confirms colour interpretation and pixel fidelity. FFmpeg exposes SOF3 three-component samples as RGB/BGR while TIFF declares YCbCr; output may therefore require additional interpretation. Only the observed single-page, single-strip, 8-bit, 3-component, top-left layout is accepted. Unsupported layouts fail unchanged. Original files are retained. Temporary decoder files are deleted on normal completion or handled exceptions; abrupt process termination may leave them behind. Windows job limits are not a filesystem or network sandbox.

Re-run with overwrite disabled after validating the candidate. Existing output files are not overwritten; the original conversion pipeline still decodes before checking output existence.
