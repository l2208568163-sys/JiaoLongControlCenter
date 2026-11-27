# 重打包官方 UI：解包 → 打补丁 → deps.json 登记 → makeappx → signtool
import json
import os
import re
import shutil
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORK = str(ROOT / "_work" / "msix_patch")
KIT = r"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64"
MAKEAPPX = os.path.join(KIT, "makeappx.exe")
SIGNSIGN = os.path.join(KIT, "signtool.exe")
ZIP = os.path.join(WORK, "CCU.WinUI.zip")
APP3 = os.path.join(WORK, "app3")
LOGO_OUT = str(ROOT / "src" / "ui-patch" / "bin" / "Release" / "net8.0-windows10.0.22621.0")
MOD_DLLS = ["JiaoLongLogoMod.dll"]   # 全部复制进包 + deps.json 登记（M2Mqtt 官方包内已有，不重复带）
PATCHER = str(ROOT / "src" / "tools" / "dll-patcher" / "bin" / "Debug" / "net10.0" / "DllPatch.dll")
PFX = os.path.join(WORK, "JiaoLongCCU-Port.pfx")
PFX_PWD = "JiaoLongCCU-Port-2026"
OUT_MSIX = os.path.join(WORK, "CCU.WinUI.ported.msix")

def run(cmd, **kw):
    print("$", " ".join(cmd))
    r = subprocess.run(cmd, capture_output=True, text=True, timeout=kw.pop("timeout", 300), **kw)
    out = (r.stdout or "").strip()
    err = (r.stderr or "").strip()
    if out: print(out[-2000:])
    if err: print("STDERR:", err[-2000:])
    if r.returncode != 0:
        raise SystemExit(f"FAILED rc={r.returncode}: {' '.join(cmd)}")
    return r

# 1. 解包官方原包（覆盖式，不删目录）
# 不 shutil.rmtree(APP3)：一次性删 570 个文件会撞上工作区 safe-delete 守卫
# (SAFE_DELETE_BULK_CONFIRM_REQUIRED)。makeappx unpack /o 会覆盖同名文件，
# 目录里的旧文件集合与包内完全一致（补丁只在包内既有文件上改 + 注入 1 个 dll），
# 因此覆盖式解包等价于全新解包，且文件数校验仍能兜住意外残留。
if os.path.exists(APP3):
    print(f"reuse existing {APP3} (unpack /o overwrite)")
run([MAKEAPPX, "unpack", "/p", ZIP, "/d", APP3, "/o"])

# 2. 注入库 DLL 进包
for dll in MOD_DLLS:
    shutil.copy2(os.path.join(LOGO_OUT, dll), os.path.join(APP3, dll))
    print(f"copied {dll} ({os.path.getsize(os.path.join(APP3, dll))}B)")

# 3. dnlib 四补丁
run(["dotnet", PATCHER, os.path.join(APP3, "CCUWinUI.dll"), os.path.join(APP3, "JiaoLongLogoMod.dll")])

# 4. deps.json 登记（两个 target 段 + libraries，幂等；空段不带逗号）
deps_path = os.path.join(APP3, "CCUWinUI.deps.json")
txt = open(deps_path, encoding="utf-8").read()
n = 0
for dll in MOD_DLLS:
    name = os.path.splitext(dll)[0]
    if name in txt:
        print(f"deps.json: {name} already registered")
        continue
    entry_t = f'"{name}/1.0.0.0": {{"runtime": {{"{dll}": {{}}}}}}'
    entry_l = f'"{name}/1.0.0.0": {{"type": "project", "serviceable": false, "sha512": ""}}'
    for pat in (r'(".NETCoreApp,Version=v8\.0(?:/win-x64)?":\s*\{)', r'("libraries":\s*\{)'):
        def repl(m):
            global n
            n += 1
            entry = entry_l if "libraries" in m.group(1) else entry_t
            after = txt[m.end():].lstrip()
            comma = "" if after.startswith("}") else ","
            return m.group(1) + "\n      " + entry + comma
        txt = re.sub(pat, repl, txt)
    print(f"deps.json: {name} registered in {n} section(s) (running total)")
open(deps_path, "w", encoding="utf-8").write(txt)
json.load(open(deps_path, encoding="utf-8"))  # 合法性校验
total_sections = 3 * len(MOD_DLLS)
if n != total_sections:
    raise SystemExit(f"deps.json sections matched: {n}, expected {total_sections}")

# 5. manifest 显示名 + Publisher
APP_NAME = "蛟龙控制台"
mf_path = os.path.join(APP3, "AppxManifest.xml")
mf = open(mf_path, encoding="utf-8").read()
old_pub = 'Publisher="CN=AISTONE GLOBAL (SUZHOU) LIMITED, O=AISTONE GLOBAL (SUZHOU) LIMITED, L=Suzhou, S=Jiangsu, C=CN, OID.1.3.6.1.4.1.311.60.2.1.1=Suzhou, OID.1.3.6.1.4.1.311.60.2.1.2=Jiangsu, OID.1.3.6.1.4.1.311.60.2.1.3=CN, SERIALNUMBER=91320594321285131E, OID.2.5.4.15=Private Organization"'
if old_pub in mf:
    mf = mf.replace(old_pub, 'Publisher="CN=JiaoLongCCU-Port"')
    print("manifest: Publisher -> CN=JiaoLongCCU-Port")
elif 'Publisher="CN=JiaoLongCCU-Port"' in mf:
    print("manifest: Publisher already JiaoLongCCU-Port")
else:
    raise SystemExit("manifest: AISTONE publisher pattern not found")

# 5.1 应用显示名：包名 / 开始菜单磁贴 / uap:DisplayName 三处全部改掉
name_pairs = [
    ("<DisplayName>Control Center Utility</DisplayName>", f"<DisplayName>{APP_NAME}</DisplayName>"),
    ('uap:VisualElements DisplayName="机械革命控制中心"', f'uap:VisualElements DisplayName="{APP_NAME}"'),
    ('uap:VisualElements DisplayName="Control Center Utility"', f'uap:VisualElements DisplayName="{APP_NAME}"'),
    ("<uap:DisplayName>Control Center Utility</uap:DisplayName>", f"<uap:DisplayName>{APP_NAME}</uap:DisplayName>"),
]
renamed_mf = 0
for old, new in name_pairs:
    if old in mf:
        mf = mf.replace(old, new)
        renamed_mf += 1
open(mf_path, "w", encoding="utf-8").write(mf)
print(f"manifest: app name -> {APP_NAME} ({renamed_mf} field(s))")
if APP_NAME not in mf:
    raise SystemExit("manifest: display name replacement failed")

# 5.2 语言包里的应用名（导航标题 / 关于卡片 / 托盘提示都取这些键）
strings_dir = os.path.join(APP3, "Strings_Json")
renamed_json = 0
if os.path.isdir(strings_dir):
    for name in sorted(os.listdir(strings_dir)):
        if not name.lower().endswith(".json"):
            continue
        p = os.path.join(strings_dir, name)
        s = open(p, encoding="utf-8", newline="").read()
        s2 = re.sub(r'("strLogoTitle"\s*:\s*")[^"]*(")', r"\1" + APP_NAME + r"\2", s)
        s2 = re.sub(r'("strLogoTitleControlCenter"\s*:\s*")[^"]*(")', r"\1" + APP_NAME + r"\2", s2)
        if s2 != s:
            open(p, "w", encoding="utf-8", newline="").write(s2)
            renamed_json += 1
print(f"strings: app name patched in {renamed_json} json file(s)")

# 6. 删除 BlockMap / 签名（打包器重建）
for f in ("AppxBlockMap.xml", "AppxSignature.p7x"):
    p = os.path.join(APP3, f)
    if os.path.exists(p):
        os.remove(p)
        print("removed", f)

# makeappx unpack 不落 [Content_Types].xml；572 - 3 + 注入库数
n_files = sum(len(fs) for _, _, fs in os.walk(APP3))
expect = 572 - 3 + len(MOD_DLLS)
print(f"app3 ready: {n_files} files (expect {expect})")
if n_files != expect:
    raise SystemExit(f"unexpected file count: {n_files}")

# 7. makeappx pack
if os.path.exists(OUT_MSIX):
    os.remove(OUT_MSIX)
run([MAKEAPPX, "pack", "/d", APP3, "/p", OUT_MSIX, "/o"])

# 8. signtool sign + verify
run([SIGNSIGN, "sign", "/fd", "SHA256", "/f", PFX, "/p", PFX_PWD, OUT_MSIX])
run([SIGNSIGN, "verify", "/pa", OUT_MSIX])
print("ALL OK ->", OUT_MSIX, os.path.getsize(OUT_MSIX), "bytes")
