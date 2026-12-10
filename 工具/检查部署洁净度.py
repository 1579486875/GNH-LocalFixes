# -*- coding: utf-8 -*-
"""检查部署目录洁净度

背景（2026-12-09 R206-R255 十轮审查发现）：
  我们维护的模组部署到 Mods\\ 时，会把仓库里的一些**开发用文件**一起复制过去，
  包括 .gitattributes / .gitignore / Source\\ / tools\\ / 备份\\ / 文档\\ 等。
  游戏不读它们，但如果这个模组发布到工坊，**上传时会被一起打包**。

实测清掉的量：
  OneBedToSleep_Multibed  Source\\  21 文件 / 2,290.8 KB（含 NuGet 依赖包）
  WorldEdit 2.0           Source\\  94 文件 /   438.4 KB
  米莉拉 / 床铺 / RJW寄生虫  Source\\  各 1 文件
  CoreZh                  .gitattributes + .gitignore + tools\\

用法：
  python 工具\\检查部署洁净度.py            # 扫全部已部署的模组
  python 工具\\检查部署洁净度.py --fix      # 顺带清理（会先备份）
  python 工具\\检查部署洁净度.py --mods <游戏Mods目录>   # 换 Mods 路径

退出码：0 = 全部干净；1 = 有垃圾（--fix 模式下清理成功也返回 0）
"""
import argparse
import os
import shutil
import sys
import time
import xml.etree.ElementTree as ET

# 仓库根目录（相对本脚本）
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)

# 默认 Mods 路径（可被 --mods 覆盖）。
# 游戏安装目录属于「本机环境固定值」，不随仓库位置变，允许硬编码。
DEFAULT_MODS = os.environ.get('RIMWORLD_MODS') or (
    'D:' + chr(92) + 'steam' + chr(92) + 'steamapps' + chr(92) +
    'common' + chr(92) + 'RimWorld' + chr(92) + 'Mods')

# 8 个仓库的相对位置 —— 从脚本自身位置推导，不硬编码绝对路径。
# HERE = <repo>/工具 ；REPO = <repo> ；MODFIX = <modfix> ；TAML = <TAML>
MODFIX = os.path.dirname(REPO)
TAML = os.path.dirname(MODFIX)

REPO_ROOTS = [
    REPO,                                                         # 本仓库
    os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods'),
    os.path.join(TAML, 'RimWorld-CoreZh-GNH'),
    os.path.join(TAML, 'NudityMattersMoreOpinions-CN'),
    os.path.join(TAML, 'RJW寄生虫-中文补全'),
    os.path.join(TAML, '米莉拉关键物品制作补丁-MiliraKeyComponentPatch'),
    os.path.join(TAML, 'MihoChildrenTextureFix'),
    os.path.join(TAML, '床铺增益建筑通用兼容-Universal Bed Facility Compatibility'),
]

# 不该出现在部署目录顶层的条目
BAD_NAMES = {
    '.gitattributes', '.gitignore', '.git', '.editorconfig',
    'tools', 'Source', '源码', 'obj', 'bin',
    '_backup', '备份', '工具', '文档', '打包', '展示图', '引用', 'refs',
}

# 不该出现在部署目录任意位置的文件名特征
BAD_FILE_HINTS = ('.bak', '.orig', '~', '.csproj', '.sln', '.pdb')



# ── 兜底判据（2026-12-10 加）：author / 目录名命中也算「我们维护的」 ──
# 为什么需要：白名单原本只认「packageId 在 8 仓库里」。
# 实测漏掉 RimTalk-ET-Prompt-CN（顶层有 .gitattributes/.gitignore）与
# 金鸢尾兰鼠族基因兼容修复（有 loadFolders.xml.bak-*）—— 它们当时刚入库、还不在白名单。
OUR_AUTHOR_MARKS = ('大赢经直插白皮赢道', 'GNH', 'gnh')
OUR_DIR_MARKS = ('(GNH', 'GNH 本地分支', 'GNH 1.7', 'GNH 修复', 'GNH本地')


def is_ours_by_about(mod_dir):
    """兜底：按 About 的 author 或目录名判断是否我们维护的"""
    import xml.etree.ElementTree as _ET
    a = os.path.join(mod_dir, 'About', 'About.xml')
    if os.path.isfile(a):
        try:
            r = _ET.fromstring(open(a, 'rb').read().decode('utf-8-sig'))
            au = (r.findtext('author') or '')
            if any(m in au for m in OUR_AUTHOR_MARKS):
                return True
            pkg = (r.findtext('packageId') or '')
            if pkg.lower().startswith('gnh.'):
                return True
        except Exception:
            pass
    base = os.path.basename(mod_dir.rstrip('/\\'))
    return any(m in base for m in OUR_DIR_MARKS)

def _lp(p):
    ap = os.path.abspath(p)
    return ap if ap.startswith('\\\\?\\') else '\\\\?\\' + ap


def read_pkg(modroot):
    try:
        r = ET.fromstring(open(_lp(os.path.join(modroot, 'About', 'About.xml')), 'rb')
                          .read().decode('utf-8-sig'))
        return ((r.findtext('packageId') or '').strip().lower(),
                (r.findtext('name') or '').strip())
    except Exception:
        return ('', '')


def collect_our_packages():
    """扫 8 个仓库，收集我们维护的所有 packageId"""
    ours = {}
    for base in REPO_ROOTS:
        if not os.path.isdir(_lp(base)):
            continue
        cands = []
        if os.path.isfile(_lp(os.path.join(base, 'About', 'About.xml'))):
            cands.append(base)
        else:
            for d in os.listdir(_lp(base)):
                p = os.path.join(base, d)
                if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
                    cands.append(p)
        for m in cands:
            pkg, nm = read_pkg(m)
            if pkg:
                ours[pkg] = (nm or os.path.basename(m), m)
    return ours


def scan_one(dep_dir):
    """返回 (垃圾清单, 文件数, 字节数)"""
    bad = []
    nfile = 0
    size = 0
    for dp, dn, fn in os.walk(_lp(dep_dir)):
        rel = os.path.relpath(dp[4:] if dp.startswith('\\\\?\\') else dp, dep_dir)
        top = rel.split(os.sep)[0] if rel != '.' else ''
        if top in BAD_NAMES:
            # 整个目录算一处，不往里走
            if top not in [b[0] for b in bad]:
                sub_n = sum(len(f) for _, _, f in os.walk(os.path.join(dep_dir, top)))
                sub_sz = sum(os.path.getsize(_lp(os.path.join(d2, f)))
                             for d2, _, fs in os.walk(os.path.join(dep_dir, top)) for f in fs)
                bad.append(('目录', top, sub_n, sub_sz))
            dn[:] = []
            continue
        for f in fn:
            nfile += 1
            fp = os.path.join(dp, f)
            try:
                sz = os.path.getsize(_lp(fp))
            except Exception:
                sz = 0
            size += sz
            r2 = f if rel == '.' else os.path.join(rel, f)
            if rel == '.' and f in BAD_NAMES:
                bad.append(('文件', f, 1, sz))
            elif any(h in f for h in BAD_FILE_HINTS):
                bad.append(('文件', r2, 1, sz))
    return bad, nfile, size


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--mods', default=DEFAULT_MODS)
    ap.add_argument('--fix', action='store_true', help='清理垃圾（先备份）')
    args = ap.parse_args()

    if not os.path.isdir(_lp(args.mods)):
        print('❌ Mods 目录不存在：%s' % args.mods)
        return 1

    ours = collect_our_packages()
    print('我们维护的模组：%d 个 packageId' % len(ours))
    print()

    # 在 Mods 里找我们已部署的
    deployed = []
    for d in sorted(os.listdir(_lp(args.mods))):
        p = os.path.join(args.mods, d)
        if not os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
            continue
        pkg, nm = read_pkg(p)
        # 2026-12-10 修：原本只认「packageId 在 8 仓库里」。
        # 于是「author 写着我们、但 packageId 没入库」的模组会被漏掉 ——
        # 实测漏了 RimTalk-ET-Prompt-CN（顶层有 .gitattributes/.gitignore）与
        # 金鸢尾兰鼠族基因兼容修复（有 loadFolders.xml.bak-*），当时它们刚入库、还不在白名单。
        # 现在加兜底：author 含我们署名、或目录名带 GNH 标记，也算我们维护的。
        if pkg in ours:
            deployed.append((d, p, pkg, ours[pkg][0]))
        elif is_ours_by_about(p):
            deployed.append((d, p, pkg, nm))

    print('已部署：%d 个' % len(deployed))
    print()

    bak_dir = None
    if args.fix:
        bak_dir = os.path.join(HERE, '..', '_scratch',
                               '部署清理备份-' + time.strftime('%Y%m%d-%H%M%S'))
        bak_dir = os.path.abspath(bak_dir)
        os.makedirs(bak_dir, exist_ok=True)
        print('备份目录：%s' % bak_dir)
        print()

    dirty_count = 0
    total_freed = 0
    for d, p, pkg, nm in deployed:
        bad, nfile, size = scan_one(p)
        if not bad:
            print('  ✅ %-46s %d 文件' % (d[:46], nfile))
            continue
        dirty_count += 1
        print('  ⚠ %-46s %d 文件' % (d[:46], nfile))
        for kind, name, n, sz in bad:
            print('       %s %-30s %d 文件 / %.1f KB' % (kind, name[:30], n, sz / 1024.0))
            total_freed += sz
            if args.fix:
                src = os.path.join(p, name)
                dst = os.path.join(bak_dir, d + '__' + name.replace(os.sep, '_'))
                try:
                    if kind == '目录':
                        shutil.copytree(_lp(src), _lp(dst))
                        shutil.rmtree(_lp(src))
                    else:
                        shutil.copy2(_lp(src), _lp(dst))
                        os.remove(_lp(src))
                    print('            → 已清理')
                except Exception as e:
                    print('            → 清理失败：%s' % str(e)[:60])

    print()
    print('=' * 72)
    if dirty_count == 0:
        print('✅ 全部部署目录干净')
        return 0
    print('%s %d 个模组有垃圾，合计 %.1f KB' % (
        '已清理' if args.fix else '发现', dirty_count, total_freed / 1024.0))
    return 0 if args.fix else 1


if __name__ == '__main__':
    sys.exit(main())
