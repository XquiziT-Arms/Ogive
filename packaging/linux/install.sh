#!/bin/sh
# Ogive on Linux: adds Ogive to this user's applications menu and desktop, and lets load files (.grtload, .gmpload)
# open with it. No administrator, nothing copied: the menu entry starts Ogive from this folder, so move the folder
# where you want to keep it first, then run this from it.
#   ./install.sh              add the menu entry, the desktop icon and the load file type (again after a move)
#   ./install.sh --uninstall  remove them (this folder, your loads and your settings stay)
# GPL-3.0-only, like Ogive; see LICENSE.txt.
here=$(cd "$(dirname "$0")" && pwd) || exit 1
data="${XDG_DATA_HOME:-$HOME/.local/share}"
case "$data" in /*) ;; *) data="$HOME/.local/share" ;; esac
menu="$data/applications/ogive.desktop"
mime="$data/mime/packages/ogive-load.xml"
icon="$data/icons/hicolor/256x256/apps/ogive.png"
# Ogive's settings folder, as Ogive finds it: $XDG_CONFIG_HOME only when it is an absolute path (the XDG rule)
config="${XDG_CONFIG_HOME:-$HOME/.config}"
case "$config" in /*) ;; *) config="$HOME/.config" ;; esac

say() { printf '%s\n' "$*"; }
die() { printf 'install.sh: %s\n' "$*" >&2; exit 1; }
desktop_dir() {
  d=$(xdg-user-dir DESKTOP 2>/dev/null) || d=
  [ -n "$d" ] && [ "$d" != "$HOME" ] || d="$HOME/Desktop"
  printf '%s\n' "$d"
}
refresh() {
  command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" >/dev/null 2>&1
  command -v update-mime-database >/dev/null 2>&1 && update-mime-database "$data/mime" >/dev/null 2>&1
  return 0
}

if [ "${1:-}" = --uninstall ]; then
  rm -f "$menu" "$mime" "$icon" "$(desktop_dir)/ogive.desktop"
  refresh
  say "Removed Ogive's menu entry, desktop icon and load file type."
  say "This folder, your loads and your settings ($config/Ogive) are still there."
  exit 0
fi
[ $# -eq 0 ] || die "usage: ./install.sh [--uninstall]"
[ "$(uname -s)" = Linux ] || die "this is for Linux."
[ "$(uname -m)" = x86_64 ] || die "this Ogive is for 64-bit Intel/AMD PCs (x86_64); this one is $(uname -m)."
[ -x "$here/Ogive" ] || die "run it from the unzipped Ogive folder (Ogive not found beside it)."
case "$here" in *[\"\\\`\$]*) die "the folder's path holds a quote, backslash or dollar sign; move the Ogive folder and run it again." ;; esac

# 1. Can Ogive start here? The self-test checks this PC without opening a window. Only what stops Ogive starting
# refuses the install: no report at all (the runtime or a library it needs is missing), or a failed check of the
# programs, the process, the self-test itself or the screens. Anything else (a missing CJK font, say) is said, with its
# fix, and the install goes on: Ogive runs without it.
say "Checking Ogive starts on this PC..."
scratch=$(mktemp -d "${TMPDIR:-/tmp}/ogive-install-XXXXXX") || exit 1
report="$scratch/report.txt"
"$here/Ogive" --selftest "$report" >/dev/null 2>&1
code=$?
fails=$(grep '^FAIL ' "$report" 2>/dev/null | tr -d '\r')
if ! grep -q '^RESULT: ' "$report" 2>/dev/null || printf '%s\n' "$fails" | grep -Eq '^FAIL +(executables|process|self-test|crash|timeout|screens):'; then
  if [ -n "$fails" ]; then printf '%s\n' "$fails" | head -5 >&2; else tail -5 "$report" >&2 2>/dev/null; fi
  rm -rf "$scratch"
  die "Ogive cannot start on this PC; see READ ME.txt for the libraries it needs."
fi
rm -rf "$scratch"
if [ "$code" -ne 0 ] && [ -n "$fails" ]; then
  say "Ogive starts here, but some checks failed:"
  printf '%s\n' "$fails" | sed 's/^/  /'
  if printf '%s\n' "$fails" | grep -Eq '^FAIL +(font: (Japanese|Chinese|Korean)|fit: (ja|zh|ko))'; then
    say "Japanese, Chinese and Korean text needs a CJK font: install the package fonts-noto-cjk (Ubuntu, Debian),"
    say "google-noto-sans-cjk-fonts (Fedora) or noto-fonts-cjk (Arch). English and the other languages show without it."
  fi
  say "Installing anyway; READ ME.txt says what Ogive needs."
fi

# 2. The icon, the load file type and the menu entry.
mkdir -p "$(dirname "$menu")" "$(dirname "$mime")" "$(dirname "$icon")" || exit 1
cp "$here/Ogive.png" "$icon" || exit 1
cat >"$mime" <<'XML' || exit 1
<?xml version="1.0" encoding="UTF-8"?>
<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">
  <mime-type type="application/x-grtload">
    <comment>Gordon's Reloading Tool load</comment>
    <glob pattern="*.grtload"/>
    <glob pattern="*.gmpload"/>
  </mime-type>
</mime-info>
XML
# the Desktop Entry spec: a % in Exec is written %% (field codes such as %F are the only single ones)
exec_here=$(printf '%s' "$here" | sed 's/%/%%/g')
entry() {
  cat <<ENTRY
[Desktop Entry]
Type=Application
Name=Ogive
Comment=Internal ballistics simulator
Exec="$exec_here/Ogive" %F
Path=$here
Icon=ogive
Terminal=false
Categories=Utility;
MimeType=application/x-grtload;
ENTRY
}
entry >"$menu" || exit 1
desk="$(desktop_dir)"
if [ -d "$desk" ]; then
  entry >"$desk/ogive.desktop" && chmod +x "$desk/ogive.desktop"
  # GNOME and Ubuntu only start a desktop icon that is executable and trusted
  command -v gio >/dev/null 2>&1 && gio set "$desk/ogive.desktop" metadata::trusted true 2>/dev/null
fi
refresh
say ""
say "Done. Start Ogive from your applications menu or the icon on your desktop."
say "Moved this folder? Run ./install.sh again from its new place. To remove: ./install.sh --uninstall"
