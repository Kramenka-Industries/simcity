export DOTNET_CLI_HOME := env_var_or_default("DOTNET_CLI_HOME", "/tmp/simcity-dotnet")

# Compile against the assemblies in the selected game installation.
build:
    dotnet build SimcityCargo.csproj -v:minimal

# Build the plugin and exercise it against the installed game's fit check.
test:
    dotnet run --project tools/CargoTests/CargoTests.csproj
    dotnet run --project tools/RampTests/RampTests.csproj

# Copy the plugin into the selected game's BepInEx folder.
install: build
    #!/usr/bin/env bash
    set -euo pipefail
    game_dir="$(dotnet msbuild SimcityCargo.csproj -getProperty:GameDir)"
    plugin_dir="$game_dir/BepInEx/plugins"
    if [[ ! -d "$plugin_dir" ]]; then
      printf 'Missing BepInEx plugins directory: %s\n' "$plugin_dir" >&2
      exit 1
    fi
    install -m 644 bin/SimcityCargo.dll "$plugin_dir/SimcityCargo.dll"
    legacy="$plugin_dir/SimcityVL49Cargo.dll"
    if [[ -f "$legacy" ]]; then
      mv --backup=numbered "$legacy" "$legacy.disabled"
    fi
    printf '%s\n' "$plugin_dir/SimcityCargo.dll"

# Inspect game assembly types, fields, method signatures, and optional IL.
inspect type method="":
    #!/usr/bin/env bash
    set -euo pipefail
    managed="$(dotnet msbuild tools/AssemblyInspector/AssemblyInspector.csproj -getProperty:GameManagedDir)"
    dotnet run --project tools/AssemblyInspector/AssemblyInspector.csproj -- "$managed/Assembly-CSharp.dll" {{quote(type)}} {{quote(method)}}
