#!/usr/bin/env bash
# Prints the id of an iPhone simulator on this Mac, from the newest iOS it has.
set -euo pipefail
xcrun simctl list devices available -j | python3 -c '
import json, re, sys
def version(name): return [int(n) for n in re.findall(r"\d+", name.rsplit(".", 1)[-1])]
runtimes = {k: v for k, v in json.load(sys.stdin)["devices"].items() if "SimRuntime.iOS" in k}
for runtime in sorted(runtimes, key=version, reverse=True):
    for device in runtimes[runtime]:
        if device["name"].startswith("iPhone"):
            print(device["udid"])
            sys.exit()
sys.exit("There is no iPhone simulator on this Mac.")'
