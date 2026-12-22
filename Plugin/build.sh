#!/bin/zsh

set -euo pipefail

native_dir="${0:A:h}"
project_dir="$native_dir:h"
source_files=(
    "$native_dir/RVMPlugin.mm"
    "$native_dir/RVMContext.mm"
    "$native_dir/RVMModel.mm"
    "$native_dir/RVMAlphaTexturePool.mm"
)
plist_file="$native_dir/Info.plist"
plugins_dir="$project_dir/Packages/jp.keijiro.rvm-coreml/Runtime/Plugins"
bundle_dir="$plugins_dir/macOS/RVMPlugin.bundle"
binary_dir="$bundle_dir/Contents/MacOS"
ios_library="$plugins_dir/iOS/libRVMPlugin.a"
unity_version=$(sed -n 's/^m_EditorVersion: //p' "$project_dir/ProjectSettings/ProjectVersion.txt")
plugin_api_dir="/Applications/Unity/Hub/Editor/$unity_version/Unity.app/Contents/Resources/PluginAPI"

if [[ ! -f "$plugin_api_dir/IUnityGraphicsMetal.h" ]]; then
    echo "Unity Metal plugin headers were not found at $plugin_api_dir" >&2
    exit 1
fi

common_flags=(
    -std=c++17
    -fobjc-arc
    -fvisibility=hidden
    -I "$plugin_api_dir"
)

# macOS: a universal loadable bundle

mkdir -p "$binary_dir"
cp "$plist_file" "$bundle_dir/Contents/Info.plist"

xcrun --sdk macosx clang++ \
    "${common_flags[@]}" \
    -bundle \
    -arch arm64 \
    -arch x86_64 \
    -mmacosx-version-min=14.0 \
    -framework Foundation \
    -framework CoreML \
    -framework CoreVideo \
    -framework IOSurface \
    -framework Metal \
    "${source_files[@]}" \
    -o "$binary_dir/RVMPlugin"

codesign --force --sign - "$bundle_dir"
echo "Built $bundle_dir"

# iOS: a device-only static library, linked into the Xcode project by Unity. iOS 17
# matches macOS 14 as the first release with FP16 Core ML state I/O.

object_dir=$(mktemp -d)
trap 'rm -rf "$object_dir"' EXIT

objects=()
for source in "${source_files[@]}"; do
    object="$object_dir/${source:t:r}.o"
    xcrun --sdk iphoneos clang++ \
        "${common_flags[@]}" \
        -c \
        -arch arm64 \
        -miphoneos-version-min=17.0 \
        "$source" \
        -o "$object"
    objects+=("$object")
done

mkdir -p "$ios_library:h"
rm -f "$ios_library"
xcrun --sdk iphoneos libtool -static -o "$ios_library" "${objects[@]}"
echo "Built $ios_library"
