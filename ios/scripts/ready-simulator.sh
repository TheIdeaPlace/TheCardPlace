#!/usr/bin/env bash
# Starts an iPhone simulator, waits until it can take a picture, and prints its id.
# A simulator that has only just started can leave its first screenshot hanging,
# which fails the test that asked for it and the one after.
set -euo pipefail
cd "$(dirname "$0")"
ID=$(./iphone-simulator.sh)
xcrun simctl bootstatus "$ID" -b >&2
PICTURE=$(mktemp -d)/ready.png
for attempt in 1 2 3 4 5; do
  # macOS has no timeout command, so perl's alarm stops one that hangs.
  if perl -e 'alarm shift; exec @ARGV' 60 xcrun simctl io "$ID" screenshot "$PICTURE" >&2; then
    echo "The simulator took a picture on attempt $attempt." >&2
    echo "$ID"
    exit 0
  fi
  echo "No picture from the simulator on attempt $attempt." >&2
  sleep 5
done
echo "The simulator started but never took a picture." >&2
exit 1
