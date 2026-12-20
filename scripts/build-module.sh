#!/usr/bin/env bash
# 打包全部模块（或单个模块）到 modules/installed/{id}/{version}/ —— Linux / macOS 版本。
# 与 scripts/build-module.ps1 逻辑等价，供 Docker 构建阶段使用（容器内为 Linux）。
#
# 用法：
#   bash scripts/build-module.sh                          # 清理并打包全部模块（Release）
#   bash scripts/build-module.sh --module tasks           # 只打包 tasks 模块
#   bash scripts/build-module.sh --configuration Debug    # 指定构建配置
set -euo pipefail

CONFIGURATION="Release"
MODULE=""
NO_CLEAN="false"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --module|-m)        MODULE="$2"; shift 2 ;;
    --configuration|-c)  CONFIGURATION="$2"; shift 2 ;;
    --no-clean)          NO_CLEAN="true"; shift ;;
    *) echo "未知参数：$1" >&2; exit 1 ;;
  esac
done

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC_MODULES_ROOT="$ROOT/src/Modules"
INSTALLED_ROOT="$ROOT/modules/installed"
TFM="net10.0"

# 宿主共享程序集：不打进模块包（由宿主统一提供，避免版本冲突）
HOST_SHARED_PATTERN='^(BlazorBoilerplate\.|System\.|Microsoft\.|netstandard|mscorlib|Npgsql|MySql|SQLite|e_sqlite3|Azure\.|BouncyCastle|Google\.|K4os\.|ZstdSharp|Mono\.|Humanizer|AntDesign|OneOf|Newtonsoft)'

json_value() {
  # 从 JSON 文件中取顶层字符串字段（取第一个匹配项，manifest 顶层字段顺序固定）
  local file="$1" key="$2"
  grep -o "\"${key}\"[[:space:]]*:[[:space:]]*\"[^\"]*\"" "$file" \
    | head -n 1 \
    | sed 's/.*:[[:space:]]*"\([^"]*\)"/\1/'
}

json_number() {
  local file="$1" key="$2"
  grep -o "\"${key}\"[[:space:]]*:[[:space:]]*[0-9-]\+" "$file" \
    | head -n 1 \
    | sed 's/.*:[[:space:]]*//'
}

echo "==> 扫描模块（$SRC_MODULES_ROOT）..."
manifest_list="$(mktemp)"
trap 'rm -f "$manifest_list"' EXIT

while IFS= read -r manifest; do
  module_dir="$(dirname "$manifest")"
  # 排除 bin/obj 下的副本
  case "$module_dir" in
    */bin/*|*/obj/*) continue ;;
  esac
  id="$(json_value "$manifest" id)"
  version="$(json_value "$manifest" version)"
  [ -n "$id" ] && [ -n "$version" ] || continue
  order="$(json_number "$manifest" displayOrder)"
  [ -n "$order" ] || order=0
  printf '%s\t%s\t%s\t%s\n' "$order" "$id" "$version" "$module_dir" >> "$manifest_list"
done < <(find "$SRC_MODULES_ROOT" -name manifest.json -type f)

if [ ! -s "$manifest_list" ]; then
  echo "错误：在 $SRC_MODULES_ROOT 下未找到任何 manifest.json" >&2
  exit 1
fi

# 按 displayOrder 升序、id 次序排序
sorted_list="$(sort -t $'\t' -k1,1n -k2,2 "$manifest_list")"

if [ "$NO_CLEAN" != "true" ]; then
  if [ -z "$MODULE" ]; then
    echo "==> 清理旧产物：$INSTALLED_ROOT"
    rm -rf "${INSTALLED_ROOT:?}"/*
  else
    while IFS=$'\t' read -r _o id _v _d; do
      [ "$id" = "$MODULE" ] && rm -rf "${INSTALLED_ROOT:?}/${id}"
    done <<< "$sorted_list"
  fi
fi

count=0
while IFS=$'\t' read -r order id version module_dir; do
  if [ -n "$MODULE" ] && [ "$id" != "$MODULE" ]; then
    continue
  fi

  count=$((count + 1))
  target_dir="$INSTALLED_ROOT/$id/$version"
  echo "[$count] 构建模块 $id v$version (order=$order)"

  dotnet build "$module_dir" -c "$CONFIGURATION" -p:CopyLocalLockFileAssemblies=true --nologo -v q
  mkdir -p "$target_dir"

  build_dir="$module_dir/bin/$CONFIGURATION/$TFM"
  if [ ! -d "$build_dir" ]; then
    echo "错误：找不到构建输出目录 $build_dir" >&2
    exit 1
  fi

  for f in "$build_dir"/*.dll "$build_dir"/*.pdb "$build_dir"/*.json; do
    [ -e "$f" ] || continue
    stem="$(basename "$f")"; stem="${stem%.*}"
    if printf '%s' "$stem" | grep -Eq "$HOST_SHARED_PATTERN"; then
      continue
    fi
    cp -f "$f" "$target_dir/"
  done
  cp -f "$module_dir/manifest.json" "$target_dir/"

  # 模块自带的本地化词典
  if [ -d "$module_dir/localization" ]; then
    cp -r "$module_dir/localization" "$target_dir/"
  fi

  # 配对的 Web RCL（{Module}.Web）
  web_dir="${module_dir}.Web"
  if [ -d "$web_dir" ]; then
    dotnet build "$web_dir" -c "$CONFIGURATION" --nologo -v q
    fe_build_dir="$web_dir/bin/$CONFIGURATION/$TFM"
    for f in "$fe_build_dir"/*.dll; do
      [ -e "$f" ] || continue
      stem="$(basename "$f")"; stem="${stem%.*}"
      if printf '%s' "$stem" | grep -Eq "$HOST_SHARED_PATTERN"; then
        continue
      fi
      cp -f "$f" "$target_dir/"
    done
    # 模块自治静态资源（/_modules/assets/{id}/**）
    if [ -d "$web_dir/assets" ]; then
      cp -r "$web_dir/assets" "$target_dir/"
    fi
    # 模块 Razor 隔离样式（*.razor.css 合并后的 *.bundle.scp.css → assets/module-{id}.scoped.css）
    scoped_bundle="$web_dir/obj/$CONFIGURATION/$TFM/scopedcss/projectbundle/$(basename "$web_dir").bundle.scp.css"
    if [ -f "$scoped_bundle" ]; then
      mkdir -p "$target_dir/assets"
      cp -f "$scoped_bundle" "$target_dir/assets/module-${id}.scoped.css"
    fi
  fi

  echo "    -> $target_dir"
done <<< "$sorted_list"

echo "==> 完成：$count 个模块已打包到 $INSTALLED_ROOT"
