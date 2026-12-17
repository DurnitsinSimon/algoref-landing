#!/bin/sh
set -eu

mcli alias set app "$Storage__Endpoint" "$Storage__AccessKey" "$Storage__SecretKey" >/dev/null
key="checks/$(cat /proc/sys/kernel/random/uuid).png"
object="app/$Storage__Bucket/$key"
echo 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=' | base64 -d > /tmp/check.png
mcli cp --quiet --attr "Content-Type=image/png" /tmp/check.png "$object"
trap 'mcli rm --force "$object" >/dev/null' EXIT
mcli cat "$object" > /tmp/download.png
cmp /tmp/check.png /tmp/download.png
status=$(curl -sS -o /dev/null -w '%{http_code}' "$Storage__Endpoint/$Storage__Bucket/$key")
[ "$status" = 403 ] || { echo "Unexpected anonymous status $status"; exit 1; }
mcli rm --force "$object"
trap - EXIT
if mcli cat "$object" >/dev/null 2>&1; then
    echo "Deleted object still readable"
    exit 1
fi
echo "PASS: image uploaded, verified, blocked for guests and deleted"
