#!/bin/sh
script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
sh "$script_dir/build.sh"
result=$?
printf '\nPress Enter to close this window...'
read -r answer
exit "$result"
