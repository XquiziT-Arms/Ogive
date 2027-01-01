#!/bin/sh
# Unblock Ogive (macOS).
# macOS blocks programs downloaded from the internet that Apple hasn't notarized, and this one isn't.
# This script clears that block (the com.apple.quarantine mark) from this Ogive folder only.
# It changes no macOS setting and needs no password.
# How to use it: open Terminal, drag this file onto the Terminal window, then press Return.
# Do this once for each new version you download. READ ME.txt has the same steps by hand.

dir=$(cd "$(dirname "$0")" && pwd -P) || exit 1
if [ ! -d "$dir/Ogive.app" ]; then
  echo "This file has to stay in the Ogive folder, next to Ogive.app."
  exit 1
fi
xattr -dr com.apple.quarantine "$dir" 2>/dev/null
if xattr -lr "$dir" 2>/dev/null | grep -q 'com\.apple\.quarantine'; then
  echo "Some files in $dir are still blocked."
  echo "Move the Ogive folder to your Documents or Applications folder and try again,"
  echo "or do the steps in READ ME.txt."
  exit 1
fi
echo "Done: Ogive is unblocked. You can now double-click Ogive.app."
