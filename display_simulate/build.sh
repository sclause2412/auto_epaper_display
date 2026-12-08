#!/bin/sh
set -eu

script_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
case "$(uname -s)" in
    Linux) os=linux ;;
    Darwin) os=osx ;;
    *) echo "Unsupported operating system: $(uname -s)" >&2; exit 1 ;;
esac
case "$(uname -m)" in
    x86_64|amd64) arch=x64 ;;
    arm64|aarch64) arch=arm64 ;;
    *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac
runtime="$os-$arch"

work_dir="$script_dir/build"
mkdir -p "$work_dir/temp"
TMPDIR="$work_dir/temp"
export TMPDIR
cached_dotnet="$work_dir/dotnet/$runtime/dotnet"

if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks | grep -q '^10\.'; then
    dotnet_cmd=$(command -v dotnet)
elif [ -x "$cached_dotnet" ] && "$cached_dotnet" --list-sdks | grep -q '^10\.'; then
    dotnet_cmd="$cached_dotnet"
else
    echo "Downloading .NET 10 SDK into the build directory..."
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$work_dir/dotnet-install.sh"
    sh "$work_dir/dotnet-install.sh" --channel 10.0 --install-dir "$work_dir/dotnet/$runtime" --no-path
    dotnet_cmd="$cached_dotnet"
fi

"$dotnet_cmd" publish "$script_dir/DisplaySimulator.csproj" -c Release -r "$runtime" -o "$work_dir/publish/$runtime" --artifacts-path "$work_dir/artifacts" --disable-build-servers
output_dir="$script_dir/bin/Release/$runtime"
mkdir -p "$output_dir"
cp "$work_dir/publish/$runtime/DisplaySimulator" "$output_dir/DisplaySimulator"
echo "Build complete: $output_dir/DisplaySimulator"
