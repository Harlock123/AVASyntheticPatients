#!/usr/bin/env bash
# Builds the user guide: the pictures (from the app, through the tests), then the Word document and its PDF.
#   docs/manual/build.sh            pictures, .docx and .pdf
#   docs/manual/build.sh --no-shots reuse the pictures in images/
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
images="$here/images"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/Directory.Build.props")"
out="$here/AVASyntheticPatients-User-Guide"

if [[ "${1:-}" != "--no-shots" ]]; then
  mkdir -p "$images"
  MANUAL_SHOTS="$images" SYNTH_SHOTS="$images" dotnet test "$repo/tests/AVASyntheticPatients.Tests" \
    --filter "FullyQualifiedName~ManualShots|FullyQualifiedName~Screenshots.Ai_chat" -v q
  # The README's other pictures aren't needed here.
  # Pieces cut from whole-window pictures: the WRITE panel, and the About box's picture.
  magick "$images/write-choices.png" -crop 290x445+0+490 +repage "$images/write-choices-panel.png"
  magick "$images/about.png" -crop 592x236+24+20 +repage "$images/about-art.png"
fi

(cd "$here" && node build.js "$version" "$out.docx")
zip -d "$out.docx" '*/' >/dev/null 2>&1 || true
soffice --headless --convert-to pdf --outdir "$here" "$out.docx" >/dev/null
echo "Wrote $out.docx and $out.pdf (version $version)."
