"""全量部署模块到 modules/installed（支持分层类库：每层 DLL 都平铺进模块目录）。
用法：python scripts/deploy_modules.py
"""
import glob
import json
import os
import shutil

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "Modules")
DEPLOY = os.path.join(ROOT, "modules", "installed")
HOST_CSS_DIR = os.path.join(ROOT, "src", "Hosts", "Smart.Framework.Host.Web", "wwwroot", "css")
NUGET = os.path.join(os.path.expanduser("~"), ".nuget", "packages")


def nuget_dll(pkg, ver, dll):
    p = os.path.join(NUGET, pkg, ver, "lib", "net6.0", dll)
    if not os.path.exists(p):
        hits = glob.glob(os.path.join(NUGET, pkg, ver, "lib", "**", dll), recursive=True)
        if hits:
            p = hits[0]
    if not os.path.exists(p):
        raise FileNotFoundError(f"私有依赖缺失: {p}")
    return p


MAPSTER = nuget_dll("mapster", "7.4.0", "Mapster.dll")
MAPSTER_CORE = nuget_dll("mapster.core", "1.2.1", "Mapster.Core.dll")
CRONOS = nuget_dll("cronos", "0.13.0", "Cronos.dll")

manifests = [p for p in glob.glob(os.path.join(SRC, "**", "manifest.json"), recursive=True)
             if os.sep + "obj" + os.sep not in p and os.sep + "bin" + os.sep not in p]
print(f"部署 {len(manifests)} 个模块")

for mf in sorted(manifests):
    with open(mf, encoding="utf-8") as f:
        man = json.load(f)
    module_dir = os.path.dirname(mf)
    parent_dir = os.path.dirname(module_dir)
    dest = os.path.join(DEPLOY, man["id"], man.get("version", "1.0.0"))
    os.makedirs(dest, exist_ok=True)

    shutil.copy2(mf, os.path.join(dest, "manifest.json"))

    # 后端主程序集 + 所有分层类库 + 私有依赖
    asm = man["entryAssembly"].removesuffix(".dll")
    bin_dir = os.path.join(module_dir, "bin", "Debug", "net10.0")
    dlls = [p for p in glob.glob(os.path.join(bin_dir, asm + "*.dll"))
            if not p.endswith(".resources.dll")]
    for dll in dlls:
        shutil.copy2(dll, os.path.join(dest, os.path.basename(dll)))
        pdb = os.path.splitext(dll)[0] + ".pdb"
        if os.path.exists(pdb):
            shutil.copy2(pdb, os.path.join(dest, os.path.basename(pdb)))
    deps = os.path.join(bin_dir, asm + ".deps.json")
    if os.path.exists(deps):
        shutil.copy2(deps, os.path.join(dest, asm + ".deps.json"))

    shutil.copy2(MAPSTER, os.path.join(dest, "Mapster.dll"))
    shutil.copy2(MAPSTER_CORE, os.path.join(dest, "Mapster.Core.dll"))
    if man["id"] == "tasks":
        shutil.copy2(CRONOS, os.path.join(dest, "Cronos.dll"))

    # 前端 RCL + scoped CSS
    fe = man.get("frontendAssembly")
    if fe:
        fe_bin = os.path.join(parent_dir, fe, "bin", "Debug", "net10.0")
        for ext in (".dll", ".pdb"):
            f = os.path.join(fe_bin, fe + ext)
            if os.path.exists(f):
                shutil.copy2(f, os.path.join(dest, fe + ext))
        # scopedcss bundle 拷入模块自治 assets（经 layout.styles 插槽按需加载/卸载），
        # 不再投到宿主 wwwroot/css —— 宿主不认识任何具体模块样式。
        css = os.path.join(parent_dir, fe, "obj", "Debug", "net10.0",
                           "scopedcss", "bundle", fe + ".styles.css")
        if os.path.exists(css):
            scoped_dir = os.path.join(dest, "assets")
            os.makedirs(scoped_dir, exist_ok=True)
            shutil.copy2(css, os.path.join(scoped_dir, f"module-{man['id']}.scoped.css"))

    # 本地化资源
    loc = os.path.join(module_dir, "localization")
    if os.path.isdir(loc):
        shutil.copytree(loc, os.path.join(dest, "localization"), dirs_exist_ok=True)

    # 模块自治静态资源（assets → /_modules/assets/{id}/...，样式/图片/国旗等）
    for assets in {os.path.join(module_dir, "assets"),
                   os.path.join(parent_dir, fe, "assets") if fe else None}:
        if assets and os.path.isdir(assets):
            shutil.copytree(assets, os.path.join(dest, "assets"), dirs_exist_ok=True)

    files = [p for p in os.listdir(dest) if os.path.isfile(os.path.join(dest, p))]
    print(f"  {man['id']}@{man.get('version','1.0.0')}: {len(files)} 文件（含 {len(dlls)} 个后端程序集）")

# 清理宿主旧通道残留：模块样式已全部改为经 /_modules/assets/ 自治加载，
# 宿主 wwwroot/css/module-*.css 不再使用（保留 app.css/site.css 等宿主自身样式）。
if os.path.isdir(HOST_CSS_DIR):
    for old in glob.glob(os.path.join(HOST_CSS_DIR, "module-*.css")):
        os.remove(old)
        print(f"  清理宿主旧模块样式：{os.path.basename(old)}")

print("部署完成")
