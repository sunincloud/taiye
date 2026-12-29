# 在搜题目录执行 source ./dev-env.sh
export DOTNET_CLI_HOME="$PWD/.sdk" NUGET_PACKAGES="$PWD/.sdk/packages" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 XDG_DATA_HOME="$PWD/.sdk/data" XDG_CONFIG_HOME="$PWD/.sdk/config" XDG_CACHE_HOME="$PWD/.sdk/cache";
export XDG_RUNTIME_DIR="$PWD/.sdk/run"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$PWD/.sdk/bundles"
mkdir -p -m 700 "$XDG_RUNTIME_DIR"
