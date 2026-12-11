#!/bin/sh
# Yeni Windows sürümü yayımlar: sürümü yazar, exe'yi derler, commit'ler, dalı gönderir ve GitHub'da
# "windows-v<sürüm>" adıyla yayımlar. Kurulu Notchland'ler birkaç saat içinde kendiliğinden güncellenir.
# Kullanım: ./windows/release.sh 1.2.0 "Bu sürümde neler var"
set -e
cd "$(dirname "$0")/.."
VERSION="$1"
NOTES="${2:-Notchland Windows $1}"
case "$VERSION" in
  [0-9]*.[0-9]*.[0-9]*) ;;
  *) echo "Kullanım: $0 1.2.0 \"notlar\""; exit 1 ;;
esac
if gh release view "windows-v$VERSION" >/dev/null 2>&1; then
  echo "windows-v$VERSION zaten yayımlanmış; sürümü artır."; exit 1
fi

CSPROJ=windows/Notchland.Windows/Notchland.Windows.csproj
sed -i '' "s|<Version>.*</Version>|<Version>$VERSION</Version>|" "$CSPROJ"
./windows/build.sh

if ! git diff --quiet -- "$CSPROJ"; then
  git add "$CSPROJ"
  git commit -q -m "Windows $VERSION"
fi
BRANCH=$(git rev-parse --abbrev-ref HEAD)
git push -q -u origin "$BRANCH"
gh release create "windows-v$VERSION" build/windows/Notchland.exe \
  --target "$(git rev-parse HEAD)" \
  --title "Notchland Windows $VERSION" \
  --notes "$NOTES"
echo "Yayımlandı: windows-v$VERSION"
