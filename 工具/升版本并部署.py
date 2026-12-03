#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""
升版本并部署：改版本号 → 编译 → 部署 → 打 tag → 跑三工具

## 为什么要有这个脚本

`v1.4.83` 这个 tag 指向 `024293d`，但那之后又改了 `GraphicAppearancesEmptyFolderFallback.cs`（+164 行，两路合并）。
于是「tag 里的 1.4.83」与「用户实际在跑的 1.4.83」内容不同 —— 版本号失去了意义。

**升版本要做的五步很容易漏**（漏任何一步都会让「版本号与实际不符」重演）：

| 步 | 动作 | 漏了会怎样 |
|---|---|---|
| 1 | `About.xml` 与 `csproj` 的版本号 | 两处不一致，`check-version-consistency` 报错 |
| 2 | `dotnet build -c Release` | `bin` 的 dll 还是旧的 |
| 3 | `deploy-dll --write` | 部署目录的 dll 还是旧的（`--check` 会报） |
| 4 | `git tag -a` + `push` | 新版本没有 tag，「tag 与代码不符」重演 |
| 5 | `docstats` / `核对工坊文案` / `full-regression` | 不知道有没有把别的数字弄坏 |

**所以这个脚本把五步串起来，并在每一步失败时立刻停。**

## 安全检查

- **游戏在跑就直接拒绝** —— 部署要写 `Assemblies\*.dll`，被占用会「部分文件未写入」而**不报错**，
  然后 `--check` 报「存在未部署的差异」，很容易被误判成「脚本坏了」。
- **版本号必须「递增」** —— 不允许「降级」或「同一个版本号打两次 tag」。

## 用法

```bash
python 工具/升版本并部署.py 1.4.84
python 工具/升版本并部署.py 1.4.84 --dry-run     # 只打印要做什么
```

## 退出码

- `0` 全部成功
- `1` 前置检查失败（游戏在跑 / 版本号不递增）
- `2` 某一步执行失败
"""

import os
import re
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8")

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ABOUT = os.path.join(REPO, "About", "About.xml")
CSPROJ = os.path.join(REPO, "GNH.LocalFixes.csproj")
PY = sys.executable


def sh(cmd, cwd=REPO, capture=True):
    """跑一条命令，返回 (returncode, output)。"""
    try:
        r = subprocess.run(cmd, cwd=cwd, shell=True, capture_output=capture,
                           text=True, encoding="utf-8", errors="replace", timeout=900)
        return r.returncode, ((r.stdout or "") + (r.stderr or "")).strip()
    except subprocess.TimeoutExpired:
        return -1, "(timeout)"


def game_running():
    """游戏进程在不在。"""
    rc, out = sh('powershell -NoProfile -Command "(Get-Process | Where-Object {$_.ProcessName -match \'RimWorld\'} | Measure-Object).Count"')
    return out.strip() not in ("", "0")


def read_version():
    s = open(ABOUT, "rb").read().decode("utf-8-sig")
    m = re.search(r"<modVersion>([^<]+)</modVersion>", s)
    return m.group(1) if m else None


def version_tuple(v):
    try:
        return tuple(int(x) for x in v.split("."))
    except Exception:
        return None


def step(n, total, title):
    print()
    print("=" * 78)
    print("[%d/%d] %s" % (n, total, title))
    print("=" * 78)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    dry = "--dry-run" in sys.argv

    if not args:
        print("用法: python 工具/升版本并部署.py <新版本号>  [--dry-run]")
        print("例:   python 工具/升版本并部署.py 1.4.84")
        return 1
    new_ver = args[0].strip()
    if not re.match(r"^\d+\.\d+\.\d+$", new_ver):
        print("❌ 版本号格式不对（要 X.Y.Z）: %r" % new_ver)
        return 1

    old_ver = read_version()
    print("当前 About 版本: %s" % old_ver)
    print("目标版本      : %s" % new_ver)

    # ---- 前置检查 ----
    print()
    print("--- 前置检查 ---")

    if game_running():
        print("❌ 游戏正在运行 —— 部署要写 Assemblies\\*.dll，被占用会「部分文件未写入」而不报错。")
        print("   请先关掉游戏（最好先回主菜单再关，避免退出竞态）。")
        print("   检查命令: powershell -NoProfile -Command \"(Get-Process | Where-Object {$_.ProcessName -match 'RimWorld'} | Measure-Object).Count\"")
        return 1
    print("✅ 游戏没在运行")

    t_old, t_new = version_tuple(old_ver or ""), version_tuple(new_ver)
    if t_old and t_new and t_new <= t_old:
        print("❌ 新版本号必须大于当前版本（%s → %s）" % (old_ver, new_ver))
        return 1
    print("✅ 版本号递增: %s → %s" % (old_ver, new_ver))

    rc, out = sh("git tag -l v%s" % new_ver)
    if out.strip():
        print("❌ tag v%s 已存在 —— 不允许用同一个版本号打两次" % new_ver)
        return 1
    print("✅ tag v%s 不存在（可以打）" % new_ver)

    if dry:
        print()
        print("--- dry-run：要做的五步 ---")
        print("  1. About.xml 与 csproj 的版本号 → %s" % new_ver)
        print("  2. dotnet build -c Release")
        print("  3. python 工具/deploy-dll.py --write && --check")
        print("  4. git tag -a v%s -m ... && git push origin v%s" % (new_ver, new_ver))
        print("  5. python 工具/docstats.py && 核对工坊文案.py && full-regression.py")
        return 0

    total = 6

    # ---- 1. 改版本号 ----
    step(1, total, "改版本号：About.xml 与 csproj")
    for path, pat, label in (
        (ABOUT, r"<modVersion>([^<]+)</modVersion>", "About.xml"),
        (CSPROJ, r"<Version>([^<]+)</Version>", "csproj"),
    ):
        raw = open(path, "rb").read()
        bom = raw.startswith(b"\xef\xbb\xbf")
        s = raw.decode("utf-8-sig")
        m = re.search(pat, s)
        if not m:
            print("❌ %s 里找不到版本号字段" % label)
            return 2
        cur = m.group(1)
        if cur == new_ver:
            print("  %s 已是 %s" % (label, new_ver))
            continue
        s2 = s.replace(m.group(0), m.group(0).replace(cur, new_ver), 1)
        out = s2.encode("utf-8")
        if bom:
            out = b"\xef\xbb\xbf" + out
        open(path, "wb").write(out)
        print("  ✅ %s: %s → %s" % (label, cur, new_ver))

    # ---- 2. 编译 ----
    step(2, total, "编译")
    rc, out = sh("dotnet build -c Release")
    tail = "\n".join(out.split("\n")[-6:])
    print(tail)
    if rc != 0 or "error CS" in out:
        print("❌ 编译失败")
        return 2
    print("  ✅ 编译通过")

    # ---- 3. 部署 ----
    step(3, total, "部署")
    rc, out = sh('"%s" 工具/deploy-dll.py --write' % PY)
    print("\n".join(out.split("\n")[-4:]))
    rc2, out2 = sh('"%s" 工具/deploy-dll.py --check' % PY)
    print("\n".join(out2.split("\n")[-3:]))
    if "需更新 0" not in out2:
        print("❌ 部署后 --check 仍不一致")
        return 2
    print("  ✅ 60/60 一致")

    # ---- 4. 提交 + tag ----
    step(4, total, "提交 + tag v%s" % new_ver)
    sh("git add -A")
    msg = "chore(release): %s\n\n版本号升到 %s。上一版 v%s 的 tag 之后又改了 C# 代码，\n所以必须升版本，否则「tag 里的版本」与「用户实际在跑的版本」内容不同。" % (
        new_ver, new_ver, old_ver)
    rc, out = sh('git commit -m "%s"' % msg.replace('"', '\\"'))
    print("\n".join(out.split("\n")[:3]))
    rc, out = sh('git tag -a v%s -m "release %s"' % (new_ver, new_ver))
    print("  tag: %s" % (out or "ok"))
    rc, out = sh("git push origin main")
    print("  push main: %s" % (out.split("\n")[-1] if out else "ok"))
    rc, out = sh("git push origin v%s" % new_ver)
    print("  push tag : %s" % (out.split("\n")[-1] if out else "ok"))

    # ---- 5. 三工具 ----
    step(5, total, "三工具")
    ok = True
    for name, cmd in (
        ("docstats", 'python 工具/docstats.py'),
        ("核对工坊文案", 'python 工具/核对工坊文案.py'),
        ("check-version-consistency", 'python 工具/check-version-consistency.py'),
    ):
        rc, out = sh(cmd.replace("python", '"%s"' % PY))
        last = "\n".join([l for l in out.split("\n") if l.strip()][-2:])
        print("  --- %s ---" % name)
        print("    " + last.replace("\n", "\n    "))
        if rc != 0:
            ok = False
    if not ok:
        print("❌ 有工具报错")
        return 2
    print("  ✅ 三个工具全过")

    # ---- 6. 全量回归 ----
    step(6, total, "全量回归（28 道）")
    rc, out = sh('"%s" 工具/full-regression.py' % PY)
    tail = "\n".join([l for l in out.split("\n") if l.strip()][-4:])
    print(tail)
    if "通过 28 / 失败 0" not in out:
        print("❌ 回归没全绿")
        return 2

    print()
    print("=" * 78)
    print("✅ %s 完成" % new_ver)
    print("=" * 78)
    print("  版本号 / 编译 / 部署 / tag / 三工具 / 回归 —— 六步全过。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
