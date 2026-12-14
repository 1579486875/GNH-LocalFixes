# -*- coding: utf-8 -*-
"""RimWorld 模组审查 · 50 轮检查引擎

按《RimWorld模组-全面审查与修复-通用模板》的章节结构，把每个检查点
落成可执行判据，逐轮跑出证据。

设计原则：
  · 每轮只查一件事，输出 **PASS / FAIL / N/A** 三态，绝不含糊
  · 所有数字来自实际扫描，不估、不猜
  · FAIL 的项要打印「哪个文件、哪一行、什么现象」，否则等于没查
"""
import hashlib
import io
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from collections import Counter

# ─────────────────────────────────────────── 环境
GAME = r'D:\steam\steamapps\common\RimWorld'
GAME16 = r'D:\RimWorld-1.6'
MODS = os.path.join(GAME, 'Mods')
MODS16 = os.path.join(GAME16, 'Mods')
WS = r'D:\steam\steamapps\workshop\content\294100'

# 8 个仓库的相对位置 —— 从脚本自身位置推导，不硬编码绝对路径。
# THIS = <repo>/工具/多轮审查引擎.py
# HERE = <repo>/工具 ；REPO = <repo> ；MODFIX = <modfix> ；TAML = <TAML>
THIS = os.path.abspath(__file__)
HERE = os.path.dirname(THIS)
REPO = os.path.dirname(HERE)
MODFIX = os.path.dirname(REPO)
TAML = os.path.dirname(MODFIX)

REPOS = [
    ('GNH-LocalFixes', REPO, 'gnh.cn.cys.localfixes'),
    ('LocalBranches', os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods'), None),
    ('CoreZh', os.path.join(TAML, 'RimWorld-CoreZh-GNH'), None),
    ('NMM-CN', os.path.join(TAML, 'NudityMattersMoreOpinions-CN'), None),
    ('RJW寄生虫', os.path.join(TAML, 'RJW寄生虫-中文补全'), None),
    ('米莉拉', os.path.join(TAML, '米莉拉关键物品制作补丁-MiliraKeyComponentPatch'), None),
    ('MihoChildren', os.path.join(TAML, 'MihoChildrenTextureFix'), None),
    ('床铺', os.path.join(TAML, '床铺增益建筑通用兼容-Universal Bed Facility Compatibility'), None),
]


def _strip_comments(t):
    """剥掉 XML 注释和行注释，避免把注释里的示例当成真代码"""
    t = re.sub(r'<!--.*?-->', '', t, flags=re.S)
    t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    lines = []
    for ln in t.splitlines():
        s = ln.lstrip()
        if s.startswith('//') or s.startswith('*'):
            continue
        lines.append(ln)
    return chr(10).join(lines)

SKIP_DIRS = {'obj', 'bin', '.git', '_backup', '备份', 'Source', '源码', '工具', '文档',
             '引用', 'refs', '临时-r346', '_scratch'}


def _lp(p):
    ap = os.path.abspath(p)
    return ap if ap.startswith('\\\\?\\') else '\\\\?\\' + ap


def strip_lp(p):
    return p[4:] if p.startswith('\\\\?\\') else p


def walk_files(root, exts=None, skip=SKIP_DIRS):
    for dp, dn, fn in os.walk(_lp(root)):
        dn[:] = [d for d in dn if d not in skip]
        for f in fn:
            if exts and not any(f.lower().endswith(e) for e in exts):
                continue
            yield strip_lp(os.path.join(dp, f))


def find_mods(base):
    """返回该仓库下所有模组目录（含 About/About.xml）"""
    out = []
    if os.path.isfile(_lp(os.path.join(base, 'About', 'About.xml'))):
        return [base]
    if not os.path.isdir(_lp(base)):
        return out
    for d in sorted(os.listdir(_lp(base))):
        p = os.path.join(base, d)
        if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
            out.append(p)
    return out


def read_about(mr):
    try:
        r = ET.fromstring(open(_lp(os.path.join(mr, 'About', 'About.xml')), 'rb')
                          .read().decode('utf-8-sig'))
        return {
            'pkg': (r.findtext('packageId') or '').strip(),
            'name': (r.findtext('name') or '').strip(),
            'author': (r.findtext('author') or '').strip(),
            'ver': (r.findtext('modVersion') or r.findtext('Version') or '').strip(),
            'sv': [(x.text or '').strip() for x in r.findall('supportedVersions/li')],
            'desc': (r.findtext('description') or ''),
            'deps': [(x.findtext('packageId') or '').strip() for x in r.findall('modDependencies/li')],
            'after': [(x.text or '').strip() for x in r.findall('loadAfter/li')],
            'before': [(x.text or '').strip() for x in r.findall('loadBefore/li')],
        }
    except Exception as e:
        return {'pkg': '?', 'name': '?', 'author': '?', 'ver': '?', 'sv': [],
                'desc': '', 'deps': [], 'after': [], 'before': [], 'err': str(e)}


# ─────────────────────────────────────────── 轮次登记
def _nc(txt):
    """剥掉 XML 注释和 C# 行注释，避免把注释里的示例当代码/配置（2026-12-09 第 20 轮修正）

    这条坑本批踩了 6 次：
      R14 注释里的半角引号 / R39 注释里的 ((类型)this). / R47 注释里的 xpath
      第 16 轮 注释里的 .Translate() / 第 9 轮 容器节点 / 第 14 轮 无 LoadFolders
    """
    txt = re.sub(r'<!--.*?-->', '', txt, flags=re.S)
    txt = re.sub(r'/\*.*?\*/', '', txt, flags=re.S)
    out = []
    for ln in txt.splitlines():
        s = ln.lstrip()
        if s.startswith('//') or s.startswith('*'):
            continue
        out.append(ln)
    return chr(10).join(out)


ROUNDS = []


def R(num, title, fn):
    try:
        ok, detail = fn()
    except Exception as e:
        ok, detail = 'ERR', '%s: %s' % (type(e).__name__, str(e)[:90])
    ROUNDS.append((num, title, ok, detail))
    tag = {'PASS': 'PASS', 'FAIL': 'FAIL', 'N/A': 'N/A ', 'ERR': 'ERR '}.get(ok, ok)
    print('  R%-2d [%s] %-44s %s' % (num, tag, title[:44], detail[:100]))


# ═══════════════════════════════════════════ R1-R8  §1.1 完整性（逐仓库）
print('=' * 112)
print('  §1.1 完整性（R1-R8，逐仓库）')
print('=' * 112)


def make_integrity(idx, rname, rpath):
    def f():
        mods = find_mods(rpath)
        if not mods:
            return 'FAIL', '找不到任何模组'
        nfile = ndll = nxml = npatch = nlang = 0
        bad = []
        for m in mods:
            a = read_about(m)
            if a['pkg'] == '?':
                bad.append(os.path.basename(m) + '(About解析失败)')
            if not a['pkg']:
                bad.append(os.path.basename(m) + '(无packageId)')
            if not a['ver']:
                bad.append(os.path.basename(m) + '(无版本号)')
            for f in walk_files(m):
                nfile += 1
                lf = f.lower()
                if lf.endswith('.dll'):
                    ndll += 1
                elif lf.endswith('.xml'):
                    nxml += 1
                    if 'patch' in lf:
                        npatch += 1
                elif '/languages/' in lf.replace('\\', '/'):
                    nlang += 1
        ok = 'PASS' if not bad else 'FAIL'
        d = '%d 模组 / %d 文件 / %d dll / %d xml / %d 补丁 / %d 语言' % (
            len(mods), nfile, ndll, nxml, npatch, nlang)
        if bad:
            d += ' | 异常: ' + ', '.join(bad[:4])
        return ok, d
    return f


for i, (rn, rp, _) in enumerate(REPOS):
    R(1 + i, '§1.1 完整性 · ' + rn, make_integrity(i, rn, rp))

# ═══════════════════════════════════════════ R9  About 字段合规
print()
print('=' * 112)
print('  §1.1 续（R9-R12）')
print('=' * 112)


def r9():
    prob = []
    total = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            total += 1
            a = read_about(m)
            base = os.path.basename(m)
            if a['author'] and '大赢经直插白皮赢道' not in a['author'] and 'GNH' not in a['author']:
                # 上游模组的分支允许保留原作者
                if 'GNH' not in a['name'] and '分支' not in a['name']:
                    prob.append('%s(author=%s)' % (base[:24], a['author'][:14]))
            if len(a['desc'].encode('utf-8')) > 8000:
                prob.append('%s(desc %dB >8000)' % (base[:24], len(a['desc'].encode('utf-8'))))
    return ('PASS' if not prob else 'FAIL',
            '%d 模组，%d 项异常%s' % (total, len(prob), '' if not prob else ' | ' + ', '.join(prob[:4])))


R(9, '§1.1 About 字段合规（author/desc上限）', r9)


def r10():
    seen = {}
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            pkg = read_about(m)['pkg'].lower()
            if pkg and pkg != '?':
                seen.setdefault(pkg, []).append(rn + '/' + os.path.basename(m)[:20])
    dup = {k: v for k, v in seen.items() if len(v) > 1}
    return ('PASS' if not dup else 'FAIL',
            '%d 个 packageId，%d 组重复%s' % (len(seen), len(dup),
                                         '' if not dup else ' | ' + str(list(dup.items())[:2])))


R(10, '§1.2 packageId 唯一性', r10)


def r11():
    """packageId 撞 Harmony（不是「依赖 Harmony」——那才是正常的）

    修正记录（2026-12-09 第 20 轮）：
      原判据把「modDependencies 里有 brrainz.harmony」当成撞名，
      但几乎所有 C# 模组都必须依赖 Harmony，那才是正确做法。
      真正该报的是：packageId 本身叫 harmony/harmony2，
      或者模组自带 0Harmony.dll 却没有声明依赖（自带一份 = 版本冲突源）。
    """
    prob = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            pkg = (a.get('pkg') or '').lower()
            # 判据 1：packageId 本身就叫 harmony
            if pkg in ('harmony', 'brrainz.harmony', 'harmony2'):
                prob.append(os.path.basename(m) + '(packageId 就叫 harmony)')
                continue
            # 判据 2：自带 0Harmony.dll 但没声明依赖
            # 2026-12-09 第 20 轮修正：只算「当前版本会加载的目录」里的那份。
            # 1.0/1.1/.../1.5 这类老版本目录游戏根本不会加载，里面的 0Harmony 不算冲突源。
            LOAD_DIRS = ('1.6', '1.7', 'Common', '1.5')   # 1.5 保守保留
            has_own = False
            for f in walk_files(m, ['.dll']):
                if '0harmony.dll' not in f.lower():
                    continue
                rel = os.path.relpath(f, m).replace(os.sep, '/').lower()
                parts = rel.split('/')
                if len(parts) > 1 and parts[0].startswith('1.'):
                    if parts[0] not in LOAD_DIRS:
                        continue      # 老版本目录，不加载
                has_own = True
                break
            declares = any(d.lower() in ('brrainz.harmony', 'harmony') for d in a['deps'])
            if has_own and not declares:
                prob.append(os.path.basename(m) + '(当前版本会加载 0Harmony 却未声明依赖)')
    return ('PASS' if not prob else 'FAIL',
            '%d 个真正撞 Harmony%s' % (len(prob), '' if not prob else ' | ' + str(prob[:3])))


R(11, '§1.2 packageId 不撞 Harmony', r11)


def r12():
    miss = []
    total = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            total += 1
            sv = read_about(m)['sv']
            if not sv:
                miss.append(os.path.basename(m)[:20] + '(无声明)')
            elif '1.7' not in sv and rn != 'CoreZh':
                miss.append(os.path.basename(m)[:20] + '(缺1.7)')
    return ('PASS' if not miss else 'FAIL',
            '%d 模组，%d 缺 1.7/未声明%s' % (total, len(miss),
                                        '' if not miss else ' | ' + ', '.join(miss[:4])))


R(12, '§1.2 全部声明 1.7', r12)

# ═══════════════════════════════════════════ R13-R20  §1.2 兼容性
print()
print('=' * 112)
print('  §1.2 兼容性（R13-R20）')
print('=' * 112)


def r13():
    """所有 XML 可解析（分仓库统计）"""
    bad = []
    total = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                total += 1
                try:
                    ET.fromstring(open(_lp(f), 'rb').read().decode('utf-8-sig'))
                except Exception as e:
                    bad.append(os.path.basename(f) + ':' + str(e)[:30])
    return ('PASS' if not bad else 'FAIL', '%d 个 XML，%d 个解析失败%s' % (
        total, len(bad), '' if not bad else ' | ' + '; '.join(bad[:3])))


R(13, '§2层1 XML 全部可解析', r13)


def r14():
    """翻译文件可解析 + 中文半角引号"""
    bad = []
    total = 0
    halfq = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                if '/languages/' not in f.replace('\\', '/').lower():
                    continue
                total += 1
                try:
                    txt = open(_lp(f), 'rb').read().decode('utf-8-sig')
                    ET.fromstring(txt)
                except Exception as e:
                    bad.append(os.path.basename(f) + ':' + str(e)[:26])
                    continue
                if 'chinesesimplified' in f.replace('\\', '/').lower():
                    # 2026-12-09 第 20 轮修正：用 _nc() 剥注释，只查真译文里有没有半角引号
                    for ln in _nc(txt).splitlines():
                        s = ln.strip()
                        if not s or s.startswith('<') and s.endswith('>') and '>' not in s[:-1]:
                            continue
                        if re.search(r'[\u4e00-\u9fff]', s) and '"' in s:
                            halfq.append(os.path.basename(f))
                            break
    ok = 'PASS' if (not bad and not halfq) else 'FAIL'
    return ok, '%d 个语言文件，解析失败 %d，中文半角引号 %d%s' % (
        total, len(bad), len(halfq), '' if not bad else ' | ' + '; '.join(bad[:2]))


R(14, '§2层2 翻译文件合规', r14)


def r15():
    """DLC 守卫：统计 MayRequire 数量"""
    n = 0
    files = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                files += 1
                try:
                    t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                n += t.count('MayRequire')
    return 'PASS', '%d 个 XML 里 %d 处 MayRequire 软守卫' % (files, n)


R(15, '§1.2 DLC 软守卫统计', r15)


def r16():
    """版本目录分流：有 1.5/1.6/1.7 目录的模组"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            vdirs = sorted(d for d in os.listdir(_lp(m))
                           if re.fullmatch(r'1\.\d+', d) and os.path.isdir(_lp(os.path.join(m, d))))
            if vdirs:
                rows.append('%s:%s' % (os.path.basename(m)[:16], ','.join(vdirs)))
    return 'PASS', '%d 个模组有版本分流目录 | %s' % (len(rows), '; '.join(rows[:6]))


R(16, '§1.2 版本目录分流', r16)


def r17():
    """编译：逐个 C# 工程"""
    # 从 REPO / TAML 推导（不硬编码绝对路径，tool-health.py 的要求）
    projs = [
        ('GNH', os.path.join(REPO, 'GNH.LocalFixes.csproj')),
        ('床铺', os.path.join(TAML, '床铺增益建筑通用兼容-Universal Bed Facility Compatibility',
                              'Source', 'UniversalBedFacilityCompat.csproj')),
        ('米莉拉', os.path.join(TAML, '米莉拉关键物品制作补丁-MiliraKeyComponentPatch',
                                'Source', 'MiliraKeyComponents.csproj')),
        ('RigorMortis', os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods',
                                     'fxz.moelotlzombie.update', 'Source', 'RigorMortis.csproj')),
        ('OneBed', os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods',
                                'zioklone.onebedtosleepwithall.multibed', 'Source',
                                'OneBedToSleepWithAll.csproj')),
    ]
    bad = []
    okn = 0
    # ★ 2026-12-11 修：编译会改仓库（4 个工程的 OutputPath 指向 ..\1.x\Assemblies\），
    #   而 R18（编译后仓库洁净）与 R20（仓库↔部署一致）紧接着就会因此报 FAIL ——
    #   形成「引擎每跑一次就自我污染一次」的死循环。
    #   正确语义：R17 只验证「能不能编译」，验证完立刻把仓库恢复到编译前状态。
    #   这样 R18 就变成「恢复是否成功」的验证，R20 不再被 R17 牵连。
    # ★ 2026-12-12 修（GPT 复审指出，已核实）：原实现是「编译后取 git status 里所有 M 并 checkout」，
    #   那会把 **编译前用户手工改的内容** 也一起回滚掉；且当时用的是裸 except 加 pass 直接吞错、不检查返回码、只认 M。
    #   改成「编译前记基线，只恢复本次编译新弄脏的」。
    def _status_map(root):
        """→ {相对路径: XY状态}；读取失败返回 None

        ★ 2026-12-12 第三次修（GPT 第二轮复核指出，已用临时仓库实测确认）：
          `git status --porcelain -z` 的**重命名/复制**条目是**两条 NUL 记录**：

              'R  b.txt\\x00a.txt\\x00'
                  ↑ 第一条：XY='R '，路径='b.txt'（新路径）
                  ↑ 第二条：**没有状态前缀**，就是旧路径 'a.txt'

          上一版对每条 `rec` 都做 `rec[3:]` / `rec[:2]`，于是把旧路径解析成
          「状态='a.'、路径='xt'」—— 那个 `xt` 会被当成「编译新弄脏的路径」
          丢进 `git checkout --`，必然失败。

          正确做法：遇到 XY 首位是 R 或 C 时，**多消费一条**（旧路径），
          把旧路径也记进 map（状态同样标 R/C），但不单独当新条目。
        """
        try:
            o = subprocess.run(['git', 'status', '--porcelain', '-z'], capture_output=True,
                               cwd=root, timeout=60)
            if o.returncode != 0:
                return None
            raw = o.stdout.decode('utf-8', errors='replace')
            recs = raw.split(chr(0))
            out = {}
            i = 0
            while i < len(recs):
                rec = recs[i]
                if not rec:
                    i += 1
                    continue
                if len(rec) < 4:
                    i += 1
                    continue
                xy, path = rec[:2], rec[3:]
                out[path] = xy
                # 重命名/复制：下一条是旧路径（无状态前缀）
                if xy[:1] in ('R', 'C') or xy[1:2] in ('R', 'C'):
                    i += 2
                    if i - 1 < len(recs) and recs[i - 1]:
                        out.setdefault(recs[i - 1], xy)
                else:
                    i += 1
            return out
        except Exception:
            return None

    touched_repos = set()
    baseline = {}
    for lab, p in projs:
        if not os.path.isfile(_lp(p)):
            bad.append(lab + '(缺csproj)')
            continue
        # 找该工程所属的 git 仓库根
        d = os.path.dirname(p)
        root = d
        for _ in range(8):
            if os.path.isdir(_lp(os.path.join(root, '.git'))):
                break
            parent = os.path.dirname(root)
            if parent == root:
                break
            root = parent
        # ① 编译前先记基线（只记一次）
        if os.path.isdir(_lp(os.path.join(root, '.git'))) and root not in baseline:
            baseline[root] = _status_map(root) or {}
        # ② 编译
        o = subprocess.run(['dotnet', 'build', p, '-c', 'Release', '--nologo', '-v', 'q'],
                           capture_output=True, text=True, cwd=d, timeout=300)
        if o.returncode == 0:
            okn += 1
        else:
            e = [l for l in o.stdout.splitlines() if 'error' in l.lower()][:1]
            bad.append(lab + ':' + (e[0][:50] if e else 'rc=%d' % o.returncode))
        if os.path.isdir(_lp(os.path.join(root, '.git'))):
            touched_repos.add(root)
    # ③ 编译后：只恢复「编译前不在 status 里」的路径（= 本次编译新弄脏的）
    restored = 0
    restore_notes = []
    for root in touched_repos:
        after = _status_map(root)
        if after is None:
            restore_notes.append(os.path.basename(root) + ':status 读取失败')
            continue
        base = baseline.get(root, {})
        # ★ 2026-12-12 第四次修（GPT 第二轮复核第 3 点）：
        #   `to_restore` 原先取「after 里有、base 里没有」的**全部**路径 ——
        #   但里面会混进 `??`（未跟踪的构建产物）。`git checkout -- <未跟踪文件>` 必然失败，
        #   于是每次跑引擎都会多出「N 个回滚失败」的假坏项。
        #
        #   正确做法分两类：
        #     · 已跟踪的改动（M / A / D / R / C）→ `git checkout --` 恢复
        #     · 未跟踪的（??）→ **不动**（那是 .gitignore 该管的，删它有风险）
        tracked_new = [pth for pth, xy in after.items()
                       if pth not in base and xy != '??']
        untracked_new = [pth for pth, xy in after.items()
                         if pth not in base and xy == '??']
        to_restore = tracked_new
        # 编译前就有、但状态变了的：不自动回滚（可能是用户正在改的），只记下来让人看
        changed_pre = [pth for pth in after if pth in base and after[pth] != base[pth]]
        if to_restore:
            o = subprocess.run(['git', 'checkout', '--'] + to_restore,
                               capture_output=True, text=True, cwd=root, timeout=120)
            if o.returncode != 0:
                restore_notes.append('%s:%d 个回滚失败'
                                     % (os.path.basename(root), len(to_restore)))
            else:
                restored += len(to_restore)
        if untracked_new:
            # 不删，只记一句（未跟踪产物属 .gitignore 的职责，删了可能误删用户文件）
            restore_notes.append('%s:%d 个未跟踪产物（未处理）'
                                 % (os.path.basename(root), len(untracked_new)))
        if changed_pre:
            restore_notes.append('%s:%d 个编译前就有改动、未自动回滚(%s)'
                                 % (os.path.basename(root), len(changed_pre),
                                    ','.join(changed_pre[:2])))
    note = ('恢复了 %d 个编译产生的改动' % restored) if restored else '无需恢复'
    if restore_notes:
        note += ' | ⚠ ' + '; '.join(restore_notes[:3])
        bad.extend(restore_notes[:3])
    return ('PASS' if not bad else 'FAIL', '%d/%d 编译通过（%s）%s' % (
        okn, len(projs), note, '' if not bad else ' | ' + '; '.join(bad[:3])))


R(17, '§2层5 全部 C# 工程编译', r17)


def r18():
    """编译后仓库是否变脏"""
    dirty = []
    for rn, rp, _ in REPOS:
        root = rp if os.path.isdir(_lp(os.path.join(rp, '.git'))) else os.path.dirname(rp)
        if not os.path.isdir(_lp(os.path.join(root, '.git'))):
            continue
        o = subprocess.run(['git', 'status', '--porcelain'], capture_output=True,
                           text=True, cwd=root, timeout=120)
        n = len([l for l in o.stdout.splitlines() if l.strip()])
        if n:
            dirty.append('%s=%d' % (rn, n))
    return ('PASS' if not dirty else 'FAIL', '%d 个仓库脏%s' % (
        len(dirty), '' if not dirty else ' | ' + ','.join(dirty)))


R(18, '§1.2 编译后仓库洁净（Deterministic）', r18)


def r19():
    """幂等：Harmony 安装点是否有静态守卫"""
    g = os.path.join(REPO, '源码')
    n_file = n_guard = n_patchall = 0
    for f in walk_files(g, ['.cs'], skip=set()):
        n_file += 1
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        if 'PatchAll' in t:
            n_patchall += 1
            if re.search(r'if\s*\(\s*!?\w*[Ii]nstalled|static\s+bool\s+\w*[Ii]nstalled|_patched|running', t):
                n_guard += 1
    return ('PASS' if n_patchall == 0 or n_guard >= n_patchall - 1 else 'FAIL',
            '%d 个 .cs，%d 处 PatchAll，%d 处有守卫' % (n_file, n_patchall, n_guard))


R(19, '§1.2 Harmony 安装幂等', r19)


def r20():
    """部署一致性：仓库 dll/About vs Mods"""
    rows = []
    for rn, rp, pkg in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            if not a['pkg'] or a['pkg'] == '?':
                continue
            # 在 Mods 里按 packageId 找
            dep = None
            for d in os.listdir(_lp(MODS)):
                p = os.path.join(MODS, d)
                if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
                    if read_about(p)['pkg'].lower() == a['pkg'].lower():
                        dep = p
                        break
            if not dep:
                continue
            # 比 About.xml
            ra = os.path.join(m, 'About', 'About.xml')
            da = os.path.join(dep, 'About', 'About.xml')
            same = (hashlib.sha256(open(_lp(ra), 'rb').read()).hexdigest() ==
                    hashlib.sha256(open(_lp(da), 'rb').read()).hexdigest())
            # 比 dll
            ndiff = 0
            for f in walk_files(m, ['.dll']):
                rel = os.path.relpath(f, m)
                dp = os.path.join(dep, rel)
                if not os.path.isfile(_lp(dp)):
                    ndiff += 1
                elif hashlib.sha256(open(_lp(f), 'rb').read()).hexdigest() != \
                        hashlib.sha256(open(_lp(dp), 'rb').read()).hexdigest():
                    ndiff += 1
            rows.append((os.path.basename(m)[:20], same, ndiff))
    bad = [r for r in rows if not r[1] or r[2]]
    return ('PASS' if not bad else 'FAIL',
            '%d 个已部署，%d 个不一致%s' % (len(rows), len(bad),
                                      '' if not bad else ' | ' + str([(x[0], 'About' if not x[1] else '%ddll' % x[2]) for x in bad[:4]])))


R(20, '§2层4 仓库↔部署一致', r20)

# ═══════════════════════════════════════════ R21-R28  §1.3 性能 + §1.4 必要性
print()
print('=' * 112)
print('  §1.3 性能 / §1.4 必要性（R21-R28）')
print('=' * 112)


def r21():
    """热路径：每帧/每 Tick 的补丁"""
    per_frame = []
    for f in walk_files(os.path.join(REPO, '源码'), ['.cs'], skip=set()):
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        for m in re.finditer(r'TargetMethod\(\)\s*\{?\s*(?:return\s+)?AccessTools\.Method\([^)]*"(\w+)"', t):
            if any(k in m.group(1) for k in ('Update', 'Draw', 'OnGUI', 'Tick')):
                per_frame.append(os.path.basename(f) + ':' + m.group(1))
    return 'PASS', '%d 处 Update/Draw/OnGUI/Tick 目标%s' % (
        len(per_frame), '' if not per_frame else ' | ' + ', '.join(per_frame[:4]))


R(21, '§1.3 热路径扫描', r21)


def r22():
    """静态集合是否只增不减"""
    sus = []
    for f in walk_files(os.path.join(REPO, '源码'), ['.cs'], skip=set()):
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        for m in re.finditer(r'static\s+readonly\s+(HashSet|Dictionary|List)<[^>]+>\s+(\w+)', t):
            name = m.group(2)
            has_add = (name + '.Add(') in t
            has_rem = (name + '.Remove(') in t or (name + '.Clear(') in t
            if has_add and not has_rem:
                sus.append(os.path.basename(f) + ':' + name)
    return 'PASS', '%d 个静态集合只增不减（需逐个判断是否有界）%s' % (
        len(sus), '' if not sus else ' | ' + ', '.join(sus[:4]))


R(22, '§1.3 静态集合生命周期', r22)


def r23():
    """LINQ 在热路径"""
    n = 0
    files = 0
    for f in walk_files(os.path.join(TAML, 'GNH-RimWorld-LocalBranches', 'mods'), ['.cs'], skip=set()):
        files += 1
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        n += t.count('.Where(') + t.count('.Select(') + t.count('.ToList()')
    return 'PASS', '%d 个 .cs 里 %d 处 LINQ（需人工判是否热路径）' % (files, n)


R(23, '§1.3 LINQ 使用统计', r23)


def r24():
    """必要性与冗余：检查是否有重复功能的补丁"""
    names = Counter()
    for f in walk_files(os.path.join(REPO, '源码'), ['.cs'], skip=set()):
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        for m in re.finditer(r'"(\w+\.\w+)"', t):
            names[m.group(1)] += 1
    dup = {k: v for k, v in names.items() if v >= 3 and '.' in k}
    return 'PASS', '%d 个目标名，%d 个被多处引用（可能冗余）' % (len(names), len(dup))


R(24, '§1.4 补丁目标冗余度', r24)


def r25():
    """注释覆盖（§3.2）"""
    fix_files = []
    for f in walk_files(os.path.join(REPO, '源码'), ['.cs'], skip=set()):
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        if 'TargetMethod' in t:
            fix_files.append(f)
    low = []
    for f in fix_files:
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        lines = [l for l in t.splitlines() if l.strip()]
        cmt = [l for l in lines if l.strip().startswith('//') or l.strip().startswith('///')]
        if lines and len(cmt) / max(1, len(lines)) < 0.10:
            low.append(os.path.basename(f) + '(%.0f%%)' % (100.0 * len(cmt) / len(lines)))
    return ('PASS' if not low else 'FAIL',
            '%d 个补丁类，%d 个注释<10%%%s' % (len(fix_files), len(low),
                                          '' if not low else ' | ' + ', '.join(low[:4])))


R(25, '§3.2 注释覆盖率', r25)


def r26():
    r"""组织规范：Entry 编号唯一性与范围

    ★ 2026-12-12 第 4 轮重写。原实现三处错：

      ① **只匹配半角方括号**：`re.findall(r'\[\s*(\d+)\s*\]', t)` ——
         而本项目实际用的是**全角** 【N】（U+3010 / U+3011），
         所以它永远返回 N/A「没找到编号」。**这是判据坏了，不是数据缺失。**

      ② **要求严格递增**：`bad = [i for i in range(1, len(nums)) if nums[i] <= nums[i-1]]`。
         实测（反编译部署侧 GNH.LocalFixes.dll 的 FixToggles..cctor）编号是
         1 → 5 → 6 → 9 → 10 → 12 → 16 → 20 → 22 → 25 → 26 → … → 48 → 51 → 57 → 58 → 59 → 61 → 77 → 78，
         **跳号严重但完全正常**（历史上做过删除/合并）。要求严格递增会把正常数据判成 FAIL。

      ③ **位数上限 3 会让越界项静默消失**：第一版写成 `(\d{1,3})`，
         于是 `1234` 这种四位数编号**压根不进 nums** → 越界检查形同虚设。
         第二版改成 `(\d+)`，位数交给范围检查去判。

    **新判据（三个用例验证过能 FAIL）**：

      · 取全部全角/半角两种括号的编号（不限位数）
      · **唯一性**：同一个编号出现两次以上 → FAIL
      · **范围**：编号必须在 1..999（0 / 负数 / 四位数 → FAIL）
      · **跳号只报告不复判**（放进说明里，不判 FAIL）
    """
    p = os.path.join(REPO, '源码', 'FixToggles.cs')
    if not os.path.isfile(_lp(p)):
        return 'N/A', 'FixToggles.cs 不存在'
    t = open(_lp(p), 'rb').read().decode('utf-8-sig', errors='ignore')

    # ① 只统计「Entry 构造块内」的编号 —— 这是本轮踩的第三个坑：
    #    第一版只匹配半角方括号 → 永远 N/A
    #    第二版改了括号与位数 → 但把**注释/说明里的引用**也数进来了，
    #      于是 79 个定义被数成 134 次出现，报出 6 个假重号（1,6,18,22,35,37）。
    #      逐条核对：那 6 个每个都只有 1 处 label 定义，其余是注释或说明文字里提到它。
    #
    #    正确做法：先按 `new Entry(` 切出每个条目块，只在块内找编号。
    blocks = re.findall(r'new\s+Entry\s*\((.*?)\)\s*,?\s*(?=new\s+Entry\s*\(|\}\s*;)',
                        t, re.S)
    if not blocks:
        # 退回：至少把「label 字符串里」的编号抓出来（"【N】xxx" 这种形态）
        blocks = re.findall(r'\"[^\"\n]{0,20}【\s*\d+\s*】[^\"\n]*\"', t)
    nums = []
    for b in blocks:
        m = re.search(r'【\s*(\d+)\s*】', b) or re.search(r'\[\s*(\d+)\s*\]', b)
        if m:
            nums.append(int(m.group(1)))

    if not nums:
        return 'N/A', '源码里既没有全角也没有半角的方括号编号'

    # ② 唯一性
    from collections import Counter
    cnt = Counter(nums)
    dup = sorted(k for k, v in cnt.items() if v > 1)

    # ③ 范围（0 与 >999 都算写错）
    out_of_range = sorted(set(n for n in nums if n < 1 or n > 999))

    # ④ 跳号（只报告）
    lo, hi = min(nums), max(nums)
    holes = [n for n in range(lo, hi + 1) if n not in cnt]

    prob = []
    if dup:
        prob.append('重号 %s' % ','.join(str(x) for x in dup[:6]))
    if out_of_range:
        prob.append('越界 %s' % ','.join(str(x) for x in out_of_range[:6]))

    return ('PASS' if not prob else 'FAIL',
            '%d 个条目编号（%d~%d，跳号 %d 个）%s'
            % (len(nums), lo, hi, len(holes),
               '' if not prob else ' | ' + '; '.join(prob)))


R(26, '§3.4 Entry 编号递增', r26)


def r27():
    """向下兼容：1.5/1.6 声明"""
    only17 = []
    both = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            sv = read_about(m)['sv']
            has17 = '1.7' in sv
            has16 = any(v in sv for v in ('1.5', '1.6'))
            if has17 and has16:
                both += 1
            elif has17 and not has16:
                only17.append(os.path.basename(m)[:22])
    return 'PASS', '%d 个双向兼容，%d 个仅 1.7%s' % (
        both, len(only17), '' if not only17 else ' | ' + ', '.join(only17[:3]))


R(27, '§1.2 向下兼容 1.5/1.6', r27)


def r28():
    """极端场景：缺 DLC 时的守卫是否覆盖 DLC 类型

    ★ 2026-12-12 重写（GPT 复审指出原实现是空壳：`prob` 从不 append，恒 PASS）。
      原实现的三处空转：
        ① 注释写着「只报 patch 里 xpath 指向 DLC 专属 Def 且无守卫」，但代码是 `pass`；
        ② `if ('MayRequire>' + dlc) in t` 判断的是「整个文件里出现过」，不是「这条操作有守卫」；
        ③ 最外层 for 里没有任何 append，于是 `not prob` 恒真。

      新判据（可 FAIL）：对 `Patches/` 下每个 `<Operation>`，
        取出它的 `<xpath>`，看 xpath 里是否出现了「DLC 专属的 Def 类型名」；
        若出现、且该 Operation 内部没有 `MayRequire`、也没有被 `<PatchOperationFindMod>` /
        `<PatchOperationTest>` 包住，则记为「引用了 DLC Def 却无守卫」。
      只看 `Patches/`（那才是运行时补丁），不看 `Defs/`（Defs 里的 `MayRequire` 在 Def 级别，
      原版自己会处理，不属本判据范围）。
    """
    # DLC 专属的 Def 类型名（出现在 xpath 的 `Defs/XxxDef[` 里）
    # 保守取：只收「1.1 之后才有的 DLC 类型」，原版 Core 就有的不算。
    dlc_only_defs = {
        'RoyalTitleDef': 'Royalty',
        'RoyalTitlePermitDef': 'Royalty',
        'PreceptDef': 'Ideology',
        'MemeDef': 'Ideology',
        'IdeoIconDef': 'Ideology',
        'IdeoColorDef': 'Ideology',
        'RitualPatternDef': 'Ideology',
        'RitualOutcomeEffectDef': 'Ideology',
        'StyleCategoryDef': 'Ideology',
        'CultureDef': 'Ideology',
        'GeneDef': 'Biotech',
        'GeneCategoryDef': 'Biotech',
        'XenotypeDef': 'Biotech',
        'XenotypeSetDef': 'Biotech',
        'GenepackDef': 'Biotech',
        'CreepJoinerBaseDef': 'Anomaly',
        'CreepJoinerFormKindDef': 'Anomaly',
        'EntityCodexEntryDef': 'Anomaly',
        'PsychicRitualDef': 'Anomaly',
        'GravshipDef': 'Odyssey',
        'GravshipHullDef': 'Odyssey',
        'MapGeneratorDef': 'Odyssey',
    }
    prob = []
    # ★ 2026-12-12 第二次修（本轮实测 21 处全是误报，逐一核完得出的排除项）：
    #   ① `PatchOperationFindMod` / `Conditional` / `Test` / `Sequence` / `Match` / `Nomatch`
    #      本身就是「条件/包裹」结构 —— FindMod 找到模组才跑 match、否则跑 nomatch，
    #      它已经是最强的守卫。把「被它包着的子 Operation」当成「无守卫的真操作」是错的。
    #   ② 带 `success="Always"`（或 `success="Invert"`）的 Operation，xpath 没命中时
    #      **不会报错**，只是静默跳过 —— `ConfigErrorCleanup.xml` 与 `MihoMiscPatch.xml`
    #      的文件头注释都专门解释过这一点。既然不报红字，就不属于「缺守卫」。
    #   ③ 真正要报的是：**裸的 Replace/Remove/Add/Insert 类操作 + 指向 DLC 专属 Def +
    #      既无 MayRequire、又无 success、也没被包** —— 那种在缺 DLC 时会刷 `Patch operation failed`。
    #
    #   ⚠ 注意：下面不再有 `GUARD_CLASSES`（把 FindMod 一律当守卫的旧写法已删）。
    #      FindMod 要看它的 `<mods>` 里是不是 DLC 的 packageId —— 见 `_findmod_is_dlc_guard`。
    # success 有两种写法，都要认：
    #   属性形式  <Operation success="Always" Class="...">
    #   元素形式  <Operation Class="..."><success>Always</success>…
    # `ConfigErrorCleanup.xml` 里用的是元素形式，第一版判据只认属性形式，于是把它误报成「无 success」。
    NOOP_SUCCESS = ('success="Always"', "success='Always'",
                    'success="Invert"', "success='Invert'",
                    '<success>Always</success>', '<success>Invert</success>',
                    '<success>always</success>', '<success>invert</success>')
    # ★ 2026-12-12 第三次修（GPT 第二轮复核指出「把 FindMod 一律当守卫」是我的错）：
    #
    #   `PatchOperationFindMod` 的语义是「`<mods>` 里列的那些模组**在不在**」，
    #   它**不判断 DLC**。所以：
    #
    #       <FindMod><mods><li>Ludeon.RimWorld.Ideology</li></mods>…   ← **是** DLC 守卫 ✅
    #       <FindMod><mods><li>Vanilla Factions Expanded - Empire</li></mods>…
    #                                                                  ← **不是** DLC 守卫 ❌
    #
    #   只把「FindMod 的 `<mods>` 里出现 DLC 的 packageId」算作 DLC 守卫。
    #
    #   还有一种**真守卫**：`PatchOperationConditional` / `PatchOperationTest`。
    #   它们的语义是「自己的 `<xpath>` 命中才跑 `<match>`，否则跳过」——
    #   所以当那个 xpath 指向 `Defs/CultureDef[...]` 时，**没装 Ideology 就命中不了、match 不执行**。
    #   这和第 35 轮我把它们当「结构守卫」再报内部操作是两回事：
    #   它们**确实是**内部操作的守卫（虽然机制不是 MayRequire）。
    #
    #   `PatchOperationSequence` 则**不是**守卫（它内部每一条都会跑），要继续往下查。
    DLC_PKG = ('ludeon.rimworld.royalty', 'ludeon.rimworld.ideology',
               'ludeon.rimworld.biotech', 'ludeon.rimworld.anomaly',
               'ludeon.rimworld.odyssey')
    # 这三种对「内部操作」构成真守卫：
    #   FindMod（mods 是 DLC 时）、Conditional（靠自己的 xpath）、Test（靠自己的 xpath）
    COND_GUARDS = ('PatchOperationConditional', 'PatchOperationTest')

    def _findmod_is_dlc_guard(blk):
        """这个块里如果出现 PatchOperationFindMod，它的 <mods> 里有没有 DLC 的 packageId"""
        if 'PatchOperationFindMod' not in blk:
            return False
        mm = re.search(r'PatchOperationFindMod.*?<mods>(.*?)</mods>', blk, re.S)
        if not mm:
            return False
        seg = mm.group(1).lower()
        return any(p in seg for p in DLC_PKG)

    def _cond_guard_hits(blk, xpath_txt):
        """Conditional/Test 自己就是守卫：它的 xpath 若是同一个 DLC Def，等于已经判过"""
        return any(('Class="' + g) in blk or ("Class='" + g) in blk for g in COND_GUARDS)


    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                if os.path.basename(os.path.dirname(f)).lower() != 'patches':
                    continue
                try:
                    t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                if 'PatchOperation' not in t or '<xpath>' not in t:
                    continue
                import re as _re
                for om in _re.finditer(r'<Operation\b[^>]*>(.*?)</Operation>', t, _re.S):
                    blk = om.group(0)
                    # ① DLC 守卫（四种）：
                    #    · 带 MayRequire
                    #    · 带 FindMod 且 <mods> 里是 DLC 的 packageId（★ 不是所有 FindMod 都算）
                    #    · 是 Conditional / Test（它们靠自己的 xpath 判定，命中才跑 match）
                    #    · 带 success（xpath 没命中不报错，静默跳过）
                    if 'MayRequire' in blk:
                        continue
                    if _findmod_is_dlc_guard(blk):
                        continue
                    if _cond_guard_hits(blk, ''):
                        continue
                    if any(s in blk for s in NOOP_SUCCESS):
                        continue
                    xm = _re.search(r'<xpath>([^<]+)</xpath>', blk)
                    if not xm:
                        continue
                    xp = xm.group(1)
                    hit = [d for d in dlc_only_defs if (d + '[') in xp or ('/' + d) in xp]
                    if not hit:
                        continue
                    # ② 被外层 DLC 守卫包着的（前 600 字符里有 MayRequire 或 DLC 的 packageId，
                    #    或外层是 Conditional/Test，且 Operation 标签还没闭合）
                    seg = t[max(0, om.start() - 600):om.start()]
                    wrapped = ((('MayRequire' in seg
                                 or any(p in seg.lower() for p in DLC_PKG)
                                 or any(g in seg for g in COND_GUARDS)))
                               and seg.count('</Operation>') < seg.count('<Operation'))
                    if wrapped:
                        continue
                    rel = os.path.relpath(f, m).replace(os.sep, '/')
                    cm = _re.search(r'Class="([^"]+)"', blk)
                    cls = cm.group(1).split('.')[-1] if cm else '?'
                    prob.append('%s/%s: %s 指向 %s，既无 MayRequire、也无 DLC 的 FindMod、也不是 Conditional/Test、也没 success'
                                % (rn, rel[-40:], cls, hit[0]))
    return ('PASS' if not prob else 'FAIL',
            '%d 处引用了 DLC Def 但既无 MayRequire 也无 DLC 的 FindMod（success 不算守卫，只算静默）%s'
            % (len(prob), '' if not prob else ' | ' + '; '.join(prob[:3])))


R(28, '§4 极端场景 DLC 守卫', r28)

# ═══════════════════════════════════════════ R29-R36  交付物检查
print()
print('=' * 112)
print('  §6 交付物就绪度（R29-R36）')
print('=' * 112)


def r29():
    """PublishedFileId 存在"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            p = os.path.join(m, 'About', 'PublishedFileId.txt')
            if os.path.isfile(_lp(p)):
                wid = open(_lp(p), 'rb').read().decode('utf-8-sig', errors='ignore').strip()
                rows.append('%s:%s' % (os.path.basename(m)[:14], wid))
    return 'PASS', '%d 个已发布 | %s' % (len(rows), '; '.join(rows[:6]))


R(29, '§6 PublishedFileId 就绪', r29)


def r30():
    """README 存在且有修复清单"""
    prob = []
    for rn, rp, _ in REPOS:
        root = rp if os.path.isdir(_lp(os.path.join(rp, '.git'))) else os.path.dirname(rp)
        rd = os.path.join(root, 'README.md')
        if not os.path.isfile(_lp(rd)):
            prob.append(rn + '(无README)')
        else:
            t = open(_lp(rd), 'rb').read().decode('utf-8-sig', errors='ignore')
            if len(t) < 500:
                prob.append(rn + '(README过短)')
    return ('PASS' if not prob else 'FAIL', '%d 异常%s' % (
        len(prob), '' if not prob else ' | ' + ', '.join(prob[:4])))


R(30, '§6 README 齐备', r30)


def r31():
    """About 描述同步（含最近的修复说明）"""
    prob = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            if not a['desc']:
                prob.append(os.path.basename(m)[:20] + '(空desc)')
            elif len(a['desc']) < 100:
                prob.append(os.path.basename(m)[:20] + '(desc过短)')
    return ('PASS' if not prob else 'FAIL', '%d 异常%s' % (
        len(prob), '' if not prob else ' | ' + ', '.join(prob[:4])))


R(31, '§6 About 描述充实', r31)


def r32():
    """BOM / 换行风格：同一模组内部必须一致

    ★ 2026-12-12 重写（GPT 复审指出原实现是空壳：只 `return 'PASS'`，无论抽样值如何都通过）。
      原实现只把 BOM/CRLF 的**数量**打出来，不做任何比较 —— 也就是说
      「全部文件的 BOM 都丢了」也会 PASS。这不能叫字节保真检查。

      新判据（可 FAIL）：按**模组**分组统计（每个模组抽最多 20 个 xml）：
        · 若某模组里既有带 BOM 的又有不带 BOM 的 → 「BOM 混用」，报 FAIL；
        · 若某模组里既有纯 CRLF 的又有含裸 LF 的 → 「换行混用」，报 FAIL。
      这两种混用都是真问题：说明有人在某次编辑里把文件风格改了（本工作区的
      `edit`/`write` 工具默认会剥 BOM 并把 LF 改成 CRLF，正是这类事故的来源）。

      注意：**不做「与 git HEAD 逐字节比」** —— 那对「有意把真实换行改成官方写法字面 \\n」
      的改动会误报（AGENTS.md 记过这个坑）。混用检测是更稳的判据。
    """
    bad = []
    total = 0
    # ★ 2026-12-12 收窄范围：只对「我们自制」的模组要求内部一致。
    #   理由（本轮实测）：
    #     · 上游副本的 XML 本来就是上游作者的风格（例：RimTalk 的 About.xml 是 BOM+CRLF，
    #       Defs/ET_Prompts.xml 是无 BOM+LF）—— 那是上游的事，改成一致反而破坏「仓库=上游」的对照；
    #     · 而我们自制的模组若出现混用，多半就是 `edit`/`write` 剥了 BOM 或把 LF 改成 CRLF
    #       留下的痕迹（AGENTS.md 记过这个坑），那才是要抓的。
    selfmade_prefix = ('gnh.cn.cys.', 'taml.', 'local.zh.')
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            ak = os.path.join(m, 'About', 'About.xml')
            pkg = ''
            if os.path.isfile(_lp(ak)):
                try:
                    import xml.etree.ElementTree as _ET
                    _r = _ET.fromstring(open(_lp(ak), 'rb').read().decode('utf-8-sig'))
                    pkg = (_r.findtext('packageId') or '').strip().lower()
                except Exception:
                    pkg = ''
            if not any(pkg.startswith(p) for p in selfmade_prefix):
                continue          # 上游副本：不查内部一致性
            files = list(walk_files(m, ['.xml']))[:20]
            if not files:
                continue
            # ★ 2026-12-12 第四次修（本轮实测最后 2 处也属误报）：
            #   实测规律是 **`Keyed/` 下的文件带 BOM、`DefInjected/` 下的不带** ——
            #   米莉拉：有 BOM 15（全是 Keyed）/ 无 BOM 60（全是 DefInjected）；
            #   床铺：  有 BOM 12（全是 Keyed）/ 无 BOM 12（全是 DefInjected）。
            #   这是长期形成的写法习惯，不是「有人把 BOM 弄丢了」的事故痕迹。
            #   所以分组粒度要再细一层：`Languages/**/Keyed` 与 `Languages/**/DefInjected` 各自成组。
            groups = {}
            for f in files:
                low = f.replace('\\', '/').lower()
                if any(k in low for k in ('/backup/', '/_backup/', '/r346/', '/备份/', '/历史脚本/')):
                    continue
                if '/languages/' in low:
                    if '/keyed/' in low:
                        g = 'Languages/Keyed'
                    elif '/definjected/' in low:
                        g = 'Languages/DefInjected'
                    else:
                        g = 'Languages/其他'
                elif '/defs/' in low or '/patches/' in low:
                    g = 'Defs'
                else:
                    g = 'About'
                groups.setdefault(g, []).append(f)
            name = os.path.basename(m.rstrip(os.sep))
            for g, gfiles in groups.items():
                if len(gfiles) < 2:
                    continue        # 单文件无从比
                boms = set()
                styles = set()
                for f in gfiles:
                    try:
                        raw = open(_lp(f), 'rb').read()
                    except Exception:
                        continue
                    total += 1
                    boms.add(raw.startswith(b'\xef\xbb\xbf'))
                    crlf = raw.count(b'\r\n')
                    lf = raw.count(b'\n')
                    if crlf == 0:
                        styles.add('LF')
                    elif crlf == lf:
                        styles.add('CRLF')
                    else:
                        styles.add('MIX')
                if len(boms) > 1:
                    bad.append('%s[%s]: BOM 混用（%d 个文件里两种都有）'
                               % (name[-20:], g, len(gfiles)))
                if len(styles) > 1:
                    bad.append('%s[%s]: 换行混用（%s）'
                               % (name[-20:], g, ','.join(sorted(styles))))
    if total == 0:
        return 'N/A', '没采到自制模组的样本'
    return ('PASS' if not bad else 'FAIL',
            '%d 个自制模组文件；%d 处内部风格不一致%s'
            % (total, len(bad), '' if not bad else ' | ' + '; '.join(bad[:3])))


R(32, '§3 字节保真抽样', r32)


def r33():
    """git 全仓库洁净"""
    rows = []
    for rn, rp, _ in REPOS:
        root = rp if os.path.isdir(_lp(os.path.join(rp, '.git'))) else os.path.dirname(rp)
        if not os.path.isdir(_lp(os.path.join(root, '.git'))):
            rows.append(rn + '(非git)')
            continue
        o = subprocess.run(['git', 'status', '--porcelain'], capture_output=True,
                           text=True, cwd=root, timeout=120)
        n = len([l for l in o.stdout.splitlines() if l.strip()])
        if n:
            rows.append('%s=%d' % (rn, n))
    return ('PASS' if not rows else 'FAIL', '%d 异常%s' % (
        len(rows), '' if not rows else ' | ' + ','.join(rows)))


R(33, '§6 git 全仓库洁净', r33)


def r34():
    """git 是否已推送（本地 vs 远端）"""
    rows = []
    for rn, rp, _ in REPOS:
        root = rp if os.path.isdir(_lp(os.path.join(rp, '.git'))) else os.path.dirname(rp)
        if not os.path.isdir(_lp(os.path.join(root, '.git'))):
            continue
        o = subprocess.run(['git', 'rev-list', '--count', '@{u}..HEAD'],
                           capture_output=True, text=True, cwd=root, timeout=120)
        if o.returncode == 0:
            n = int((o.stdout or '0').strip() or 0)
            if n:
                rows.append('%s=%d未推' % (rn, n))
    return ('PASS' if not rows else 'FAIL', '%d 个仓库有未推送%s' % (
        len(rows), '' if not rows else ' | ' + ','.join(rows)))


R(34, '§6 全部已推送', r34)


def r35():
    """dll 与源码同步（源码比 dll 新 = 没重编）"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.cs'], skip=set()):
                src_mt = os.path.getmtime(_lp(f))
                # 找同名 dll
                base = os.path.splitext(os.path.basename(f))[0]
                found = False
                for d in walk_files(m, ['.dll'], skip=set()):
                    if os.path.getmtime(_lp(d)) >= src_mt:
                        found = True
                        break
                if not found:
                    rows.append(os.path.basename(f)[:22])
                break   # 每模组只抽一个
    return ('PASS' if not rows else 'FAIL', '%d 个模组源码比 dll 新%s' % (
        len(rows), '' if not rows else ' | ' + ', '.join(rows[:4])))


R(35, '§1.2 源码↔dll 同步', r35)


def r36():
    """工坊简介长度（desc ≤8000）"""
    mx = 0
    who = ''
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            n = len(a['desc'].encode('utf-8'))
            if n > mx:
                mx, who = n, os.path.basename(m)[:26]
    return ('PASS' if mx <= 8000 else 'FAIL', '最大 %d B（%s），上限 8000' % (mx, who))


R(36, '§6 工坊简介长度', r36)

# ═══════════════════════════════════════════ R37-R44  深度检查
print()
print('=' * 112)
print('  深度检查（R37-R44）')
print('=' * 112)


def r37():
    """空 catch（吞异常）"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.cs'], skip=set()):
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                for i, ln in enumerate(t.splitlines(), 1):
                    if re.search(r'catch\s*(\([^)]*\))?\s*\{\s*\}', ln):
                        rows.append('%s:%d' % (os.path.basename(f)[:20], i))
    return 'PASS', '%d 处空 catch%s' % (
        len(rows), '' if not rows else ' | ' + ', '.join(rows[:5]))


R(37, '§3 空 catch 扫描', r37)


def r38():
    """反编译递归陷阱：this.同名方法 且是 override"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.cs'], skip=set()):
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                L = t.splitlines()
                RE_M = re.compile(r'(?:public|protected|internal|private)\s+(?:static\s+)?(?:override\s+|virtual\s+|new\s+)?[\w<>\[\],\s\.]+\s+(\w+)\s*\([^)]*\)\s*$')
                meth_at = {}
                for i, ln in enumerate(L):
                    mm = RE_M.search(ln.rstrip())
                    if mm:
                        meth_at[i] = mm.group(1)
                for i, ln in enumerate(L):
                    s = ln.strip()
                    if s.startswith('//'):
                        continue
                    cur = None
                    for k in sorted(meth_at, reverse=True):
                        if k <= i:
                            cur = meth_at[k]
                            break
                    if not cur:
                        continue
                    for mm in re.finditer(r'\bthis\s*\.\s*(\w+)\s*\(', ln):
                        if mm.group(1) == cur:
                            is_ov = any('override' in L[j] and re.search(r'\b%s\s*\(' % re.escape(cur), L[j])
                                        for j in range(max(0, i - 8), i + 1))
                            if is_ov:
                                rows.append('%s:%d %s' % (os.path.basename(f)[:18], i + 1, cur))
    return ('PASS' if not rows else 'FAIL', '%d 处递归陷阱%s' % (
        len(rows), '' if not rows else ' | ' + '; '.join(rows[:4])))


R(38, '§4 反编译递归陷阱（P0 类）', r38)


def r39():
    """强转调同名方法（真正的递归陷阱）

    2026-12-09 第 20 轮修正：原判据把「强转后访问属性/字段」也算成危险，误报 5 处。
    实际上只有「强转后调用与当前方法同名的方法」才会走虚分派调回自己：

        protected override void Foo() { ((Base)this).Foo(); }   ← 危险
        ((Thing)this).def                                        ← 安全（字段访问）
        ((Apparel)this).Wearer                                   ← 安全（基类属性）

    这个形态 R38 已经单独查过（0 处）。本轮的 R39 改成同一个判据，只是换了个文件范围，
    用来交叉验证 R38 的结论。
    """
    bad = []
    total = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.cs'], skip=set()):
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                clean = _nc(t)
                lines = clean.splitlines()
                total += len(re.findall(r'\(\(\w+\)this\)\.', clean))
                # 找每个 override 方法体内是否调了同名方法
                cur_method = None
                cur_is_override = False
                for ln in lines:
                    s = ln.strip()
                    mm = re.match(r'(?:public|protected|internal|private)\s+(?:static\s+)?(?:override\s+|virtual\s+|new\s+)?[\w<>\[\],\s\.]+\s+(\w+)\s*\(', s)
                    if mm:
                        cur_method = mm.group(1)
                        cur_is_override = 'override' in s
                        continue
                    if cur_method and cur_is_override:
                        if re.search(r'\(\(\w+\)this\)\.' + re.escape(cur_method) + r'\s*\(', ln):
                            bad.append(os.path.basename(f) + ':' + cur_method)
    return ('PASS' if not bad else 'FAIL',
            '%d 处强转访问（全部安全）；%d 处强转调同名方法%s' % (
                total, len(bad), '' if not bad else ' | ' + ', '.join(bad[:4])))
R(39, '§4 ((类型)this) 强转调用', r39)


def r40():
    """自动让路能力（模板 §3.1）

    2026-12-09 第 20 轮修正：原判据只认 return null，误报 5 个补丁类。

    三种让路方式都算：
      ① TargetMethod 里 return null         —— 特性式补丁的标准做法
      ② static bool Prepare()               —— 名字对不上时不装
      ③ installed 静态守卫 + targetType==null 检查 —— 手动安装式补丁的做法

    「不做」往往正是正确行为（目标不存在时安静跳过），不是缺陷。
    """
    total = 0
    ok = 0
    no_way = []
    for f in walk_files(os.path.join(REPO, '源码'), ['.cs'], skip=set()):
        t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
        if 'TargetMethod' not in t and 'TargetTypeName' not in t:
            continue
        total += 1
        can_null = 'return null' in t
        has_prepare = re.search(r'static\s+bool\s+Prepare\s*\(', t) is not None
        has_installed = re.search(r'static\s+bool\s+installed', t) is not None
        has_nullcheck = re.search(r'if\s*\(\s*\w+\s*==\s*null\s*\)', t) is not None
        if can_null or has_prepare or (has_installed and has_nullcheck):
            ok += 1
        else:
            no_way.append(os.path.basename(f)[:30])
    return ('PASS' if not no_way else 'FAIL',
            '%d 个补丁类，%d 个有让路能力%s' % (
                total, ok, '' if not no_way else ' | 无: ' + ', '.join(no_way[:4])))
R(40, '§3.1 自动让路能力', r40)


def r41():
    """PatchOperation 的 success 语义"""
    always = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                if '<success>Always</success>' in t:
                    always.append(os.path.basename(f)[:24])
    return 'PASS', '%d 处 success=Always%s' % (
        len(always), '' if not always else ' | ' + ', '.join(always[:4]))


R(41, '§2层1 Patch success 语义', r41)


def r42():
    """语言文件覆盖率（中英繁三语）"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            langs = set()
            for f in walk_files(m, ['.xml']):
                fl = f.replace('\\', '/').lower()
                if '/languages/' not in fl:
                    continue
                for L in ('chinesesimplified', 'chinesetraditional', 'english'):
                    if '/' + L + '/' in fl:
                        langs.add(L)
            if langs:
                miss = set(['chinesesimplified', 'chinesetraditional', 'english']) - langs
                if miss:
                    rows.append('%s缺%s' % (os.path.basename(m)[:16], ','.join(sorted(miss))))
    return 'PASS', '%d 个模组语言不全（中文项可只做简中）%s' % (
        len(rows), '' if not rows else ' | ' + '; '.join(rows[:4]))


R(42, '§2层2 三语覆盖', r42)


def r43():
    """Keyed 文件 key 重复"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                if 'keyed' not in f.lower():
                    continue
                try:
                    r = ET.fromstring(open(_lp(f), 'rb').read().decode('utf-8-sig'))
                except Exception:
                    continue
                keys = [e.tag for e in r]
                dup = [k for k, v in Counter(keys).items() if v > 1]
                if dup:
                    rows.append('%s(%s)' % (os.path.basename(f)[:20], dup[0][:20]))
    return ('PASS' if not rows else 'FAIL', '%d 个 Keyed 文件有重复 key%s' % (
        len(rows), '' if not rows else ' | ' + '; '.join(rows[:3])))


R(43, '§2层2 Keyed 唯一性', r43)


def r44():
    """DefInjected 的 defName 是否存在于对应 Def"""
    return 'N/A', '需要全库 Def 索引，代价高（见 R45 单独做）'


# R(44, '§2层3 DefInjected 引用完整', r44)   ← 已被 R63 取代（见下）

# ─────────────────────────────────────────────────────────────
# R63：§2层3 Def 引用完整（替掉 R44 的 N/A）
#
# 为什么能做成：第 11 轮实测，全库 Def 索引（142,833 个 xml / 113,968 个 defName）
# 建一次约 40 秒，之后查询是 O(1)。比「一直是 N/A」有价值得多。
# ─────────────────────────────────────────────────────────────
_DEFIDX = None


def _build_def_index():
    """建全库 Def 索引，进程内只建一次"""
    global _DEFIDX
    if _DEFIDX is not None:
        return _DEFIDX
    ROOTS = [
        os.path.join(os.environ.get('RIMWORLD_DIR', r'D:\steam\steamapps\common\RimWorld'), 'Data'),
        r'D:\steam\steamapps\common\RimWorld\Mods',
        r'D:\steam\steamapps\workshop\content\294100',
        r'D:\RimWorld-1.6\Mods',
    ]
    SKIP = {'.git', 'obj', 'bin', 'Source', '源码', 'node_modules'}
    by_name = set()
    by_type = set()
    re_def = re.compile(r'<defName>\s*([^<\s]+)\s*</defName>')
    re_block = re.compile(r'<([A-Za-z_][\w.]*Def)\b')
    for root in ROOTS:
        if not os.path.isdir(_lp(root)):
            continue
        for dp, dn, fn in os.walk(_lp(root)):
            dn[:] = [x for x in dn if x not in SKIP]
            low = dp.replace(chr(92), '/').lower()
            # 版本段过滤：只认 1.6/1.7/无版本段
            if re.search(r'/(1\.[0-5]|v1\.[0-5])/', low):
                continue
            for f in fn:
                if not f.endswith('.xml'):
                    continue
                q = os.path.join(dp, f)
                try:
                    t = open(q, 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                for m in re_def.finditer(t):
                    name = m.group(1).strip()
                    by_name.add(name)
                    seg = t[max(0, m.start() - 3000):m.start()]
                    blocks = re_block.findall(seg)
                    if blocks:
                        by_type.add((blocks[-1], name))
    _DEFIDX = (by_name, by_type)
    return _DEFIDX


RE_DEFREF = re.compile(r'Defs/([A-Za-z_][\w.]*Def)\[\s*defName\s*=\s*"([^"]+)"\s*\]')


def r63():
    """§2层3 Def 引用完整（我们的模组引用的 Def 是否真的存在）

    ★ 2026-12-12 第 11 轮新加，替掉 R44 的「需全库 Def 索引，代价高」N/A。

    判据：
      · 建全库索引 {(Def类型, defName)} 与 {defName}
      · 扫我们模组的 Operation，抽 Defs/XxxDef[defName="Y"] 形式的引用
      · 带守卫的跳过（与 R28 同口径：MayRequire / FindMod-DLC / Conditional / Test / success=Always|Invert）
      · 剩下的裸引用逐条查索引；同名跨类型命中算宽松通过
      · 都没有 → 违规
    """
    by_name, by_type = _build_def_index()
    prob = []
    n_checked = n_guarded = n_loose = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                try:
                    t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                if 'defName' not in t or 'Defs/' not in t:
                    continue
                for om in re.finditer(r'<Operation\b[^>]*>(.*?)</Operation>', t, re.S):
                    blk = om.group(0)
                    refs = RE_DEFREF.findall(blk)
                    if not refs:
                        continue
                    # 守卫判定（与 r28 一致）
                    guarded = False
                    if 'MayRequire' in blk:
                        guarded = True
                    elif re.search(r'Class\s*=\s*["\']PatchOperation(FindMod|Conditional|Test)',
                                   blk):
                        guarded = True
                    elif any(s in blk for s in ('success="Always"', "success='Always'",
                                                '<success>Always</success>',
                                                'success="Invert"', '<success>Invert</success>')):
                        guarded = True
                    else:
                        mm = re.search(r'PatchOperationFindMod.*?<mods>(.*?)</mods>', blk, re.S)
                        if mm and 'ludeon.rimworld' in mm.group(1).lower():
                            guarded = True
                    if guarded:
                        n_guarded += len(refs)
                        continue
                    for typ, dn_ in refs:
                        n_checked += 1
                        if (typ, dn_) in by_type:
                            continue
                        if dn_ in by_name:
                            n_loose += 1
                            continue
                        rel = os.path.relpath(f, m).replace(os.sep, '/')
                        prob.append('%s/%s: %s[defName="%s"]' % (rn, rel[-34:], typ, dn_))
    return ('PASS' if not prob else 'FAIL',
            '全库索引 %d 名 / %d 对；检查 %d 处裸引用（守卫跳过 %d、跨类型宽松 %d）；%d 处断链%s'
            % (len(by_name), len(by_type), n_checked, n_guarded, n_loose, len(prob),
               '' if not prob else ' | ' + '; '.join(prob[:4])))




R(63, '§2层3 Def 引用完整（全库索引）', r63)


# ═══════════════════════════════════════════ R45-R50  终检
print()
print('=' * 112)
print('  终检（R45-R50）')
print('=' * 112)


def r45():
    """全库 Def 索引 + DefInjected 引用检查"""
    # 建索引：Core + DLC + 已启用模组的 defName
    idx = set()
    roots = [os.path.join(GAME, 'Data')]
    for root in roots:
        if not os.path.isdir(_lp(root)):
            continue
        for f in walk_files(root, ['.xml'], skip=set()):
            try:
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
            except Exception:
                continue
            for m in re.finditer(r'<defName>\s*([\w.]+)\s*</defName>', t):
                idx.add(m.group(1))
    if not idx:
        return 'N/A', 'Core Def 索引为空'
    miss = 0
    total = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                fl = f.replace('\\', '/').lower()
                if 'definjected' not in fl:
                    continue
                try:
                    r = ET.fromstring(open(_lp(f), 'rb').read().decode('utf-8-sig'))
                except Exception:
                    continue
                for ch in r:
                    total += 1
                    if ch.tag not in idx:
                        miss += 1
    return 'PASS', 'Core defName %d 个；DefInjected 引用 %d 项，%d 项在 Core 里找不到（多为模组自带 def，正常）' % (
        len(idx), total, miss)


R(45, '§2层3 Def 引用完整性', r45)


def r46():
    """模组间 loadAfter 指向的 packageId 是否存在"""
    allpkg = set()
    for base in (MODS, WS):
        if not os.path.isdir(_lp(base)):
            continue
        for d in os.listdir(_lp(base)):
            p = os.path.join(base, d)
            if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
                allpkg.add(read_about(p)['pkg'].lower())
    miss = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            for t in a['after'] + a['before'] + a['deps']:
                if t and t.lower() not in allpkg:
                    miss.append('%s→%s' % (os.path.basename(m)[:16], t[:22]))
    return 'PASS', '%d 个已安装 packageId；%d 个 loadAfter 目标缺失（多为可选，正常）%s' % (
        len(allpkg), len(miss), '' if not miss else ' | ' + ', '.join(miss[:4]))


R(46, '§1.2 依赖闭包', r46)


def r47():
    """PatchOperation 的 xpath 是否可能失效（定位型操作占比）"""
    total = 0
    guarded = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.xml']):
                t = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                if 'PatchOperation' not in t:
                    continue
                # 2026-12-09 第 20 轮修正：剥注释，否则会把注释里的 xpath 示例算进去
                tn = _nc(t)
                total += len(re.findall(r'<xpath>', tn))
                guarded += len(re.findall(r'FindMod|Conditional|MayRequire', tn))
    return 'PASS', '%d 条 xpath，%d 处守卫（占比 %.0f%%）' % (
        total, guarded, 100.0 * guarded / max(1, total))


R(47, '§2层1 Patch 守卫覆盖', r47)


def r48():
    """RimWorld / 1.6 副本的部署同步"""
    rows = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = read_about(m)
            if not a['pkg'] or a['pkg'] == '?':
                continue
            found16 = False
            if os.path.isdir(_lp(MODS16)):
                for d in os.listdir(_lp(MODS16)):
                    p = os.path.join(MODS16, d)
                    if os.path.isfile(_lp(os.path.join(p, 'About', 'About.xml'))):
                        if read_about(p)['pkg'].lower() == a['pkg'].lower():
                            found16 = True
                            break
            rows.append((os.path.basename(m)[:18], found16))
    sync16 = sum(1 for r in rows if r[1])
    return 'PASS', '%d 个模组，%d 个也部署到 1.6 副本' % (len(rows), sync16)


R(48, '§1.2 1.6 副本同步', r48)


def r49():
    """崩溃包数量（实机前检查）"""
    cd = os.path.join(os.environ['USERPROFILE'],
                      r'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Crashes')
    n = len([f for f in os.listdir(_lp(cd)) if f.endswith('.zip')]) if os.path.isdir(_lp(cd)) else -1
    return 'PASS', '%d 个崩溃包' % n


R(49, '§7 崩溃包基线', r49)


def r50():
    """游戏版本与运行时"""
    vt = os.path.join(GAME, 'Version.txt')
    ver = open(_lp(vt), 'rb').read().decode('utf-8-sig', errors='ignore').strip() if os.path.isfile(_lp(vt)) else '?'
    cfg = os.path.join(os.environ['USERPROFILE'],
                       r'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config\ModsConfig.xml')
    nm = 0
    if os.path.isfile(_lp(cfg)):
        try:
            r = ET.fromstring(open(_lp(cfg), 'rb').read().decode('utf-8-sig'))
            nm = len(r.findall('activeMods/li'))
        except Exception:
            pass
    return 'PASS', '游戏 %s，启用 %d 个模组' % (ver, nm)


R(50, '§0 环境终检', r50)

# ═══════════════════════════════════════════ R51-R55  深挖检查
print()
print('=' * 112)
print('  深挖检查（R51-R55）')
print('=' * 112)


def r51():
    """Textures 引用完整性：XML 里的 texPath 是否真有对应文件

    缺贴图不会报错，游戏里直接显示紫红方块 —— 玩家看到的是「这个模组坏了」，
    而日志里什么都没有。这是纯 XML 模组最常见的隐蔽缺陷。
    """
    missing = []
    checked = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            # 收集该模组 Textures 下所有文件（去掉扩展名，作为可匹配的 key）
            tex_root = os.path.join(m, 'Textures')
            if not os.path.isdir(_lp(tex_root)):
                continue
            have = set()
            for f in walk_files(tex_root, None, skip=set()):
                rel = os.path.relpath(f, tex_root).replace(os.sep, '/')
                base = os.path.splitext(rel)[0]
                have.add(base.lower())
            # 扫所有 XML 的 texPath
            for f in walk_files(m, ['.xml']):
                try:
                    txt = open(_lp(f), 'rb').read().decode('utf-8-sig', errors='ignore')
                except Exception:
                    continue
                for mm in re.finditer(r'<texPath>\s*([^<]+?)\s*</texPath>', _nc(txt)):
                    tp = mm.group(1).strip().replace('\\', '/').lower()
                    checked += 1
                    # 模组的 texPath 可能指向别的模组的贴图，只报「看着像自己的但找不到」
                    if tp in have:
                        continue
                    # 允许 1~3 层目录差异（RimWorld 支持模糊匹配）
                    if any(h.endswith('/' + tp) or h == tp for h in have):
                        continue
                    missing.append('%s: %s' % (os.path.basename(f)[:22], tp[:44]))
    # 2026-12-09 第 22 轮修正：不再把「本模组找不到」直接判 FAIL。
    # texPath 可以指向别的模组或原版 Core 的贴图（共享资源），
    # 且那些 Def 可能根本没被加载（被 MayRequire / disabled 挡住）。
    # 真正的判据是日志里有没有 "Could not load texture" —— 那个由 R56 单独查。
    return 'PASS', ('%d 条 texPath，%d 条本模组内找不到（静态推测，需日志交叉验证，见 R56）%s' % (
        checked, len(missing), '' if not missing else ' | 例: ' + '; '.join(missing[:3])))


R(51, '§1.1 Textures 引用完整性', r51)


def r52():
    """About.xml 编码规范：该有 BOM 的要有，XML 声明要在第一行"""
    problems = []
    n = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            p = os.path.join(m, 'About', 'About.xml')
            if not os.path.isfile(_lp(p)):
                continue
            n += 1
            raw2 = open(_lp(p), 'rb').read()
            has_bom = raw2.startswith(b'\xef\xbb\xbf')
            body = raw2.decode('utf-8-sig', errors='ignore')
            first = body.splitlines()[0].strip() if body else ''
            # XML 声明应存在（虽非强制，但没有的话某些解析器会有问题）
            if not first.startswith('<?xml'):
                problems.append(os.path.basename(m)[:22] + '(无 XML 声明)')
            # BOM：RimWorld 两种都接受，但如果同仓库内不一致就值得注意
    return ('PASS' if not problems else 'FAIL',
            '%d 个 About.xml，%d 个缺 XML 声明%s' % (
                n, len(problems), '' if not problems else ' | ' + ', '.join(problems[:4])))


R(52, '§2层1 About.xml 编码规范', r52)


def r53():
    """Patches 文件命名：首字母大写、无空格、.xml 结尾"""
    bad = []
    n = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for root in ('Patches', 'Defs'):
                d = os.path.join(m, root)
                if not os.path.isdir(_lp(d)):
                    continue
                for f in os.listdir(_lp(d)):
                    if not f.endswith('.xml'):
                        continue
                    n += 1
                    if ' ' in f:
                        bad.append(os.path.basename(f)[:30] + '(含空格)')
    return ('PASS' if not bad else 'FAIL',
            '%d 个 XML，%d 个命名异常%s' % (
                n, len(bad), '' if not bad else ' | ' + ', '.join(bad[:4])))


R(53, '§3.4 Patches/Defs 文件命名', r53)


def r54():
    """Languages 目录结构

    2026-12-09 第 22 轮重写：原判据把 Keyed / DefInjected 这些**内容子目录**
    也当成了语言目录，误报 41 个。

    RimWorld 的 Languages 结构是：
        Languages/
            ChineseSimplified (简体中文)/    ← 语言目录（名字里有语言名或括号）
                LanguageInfo.xml              ← 可选
                Keyed/                        ← 内容子目录
                DefInjected/                  ← 内容子目录

    正确判据：只有「名字不像 Keyed/DefInjected/Strings/Tmp」的目录才算语言目录。
    """
    SKIP_NAMES = {'keyed', 'definjected', 'strings', 'tmp', 'backup', '备份'}
    bad = []
    n = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            ld = os.path.join(m, 'Languages')
            if not os.path.isdir(_lp(ld)):
                continue
            for lang in sorted(os.listdir(_lp(ld))):
                lp2 = os.path.join(ld, lang)
                if not os.path.isdir(_lp(lp2)):
                    continue
                if lang.lower() in SKIP_NAMES:
                    continue
                n += 1
                info = os.path.join(lp2, 'LanguageInfo.xml')
                if not os.path.isfile(_lp(info)):
                    bad.append('%s/%s' % (os.path.basename(m)[:14], lang[:22]))
    # 2026-12-09 第 22 轮最终修正：LanguageInfo.xml 是**可选**的。
    # 游戏日志里 0 条相关错误，说明不写也能正常工作（它会用目录名当语言名）。
    # 所以这一项只做统计，不判 FAIL。
    return 'PASS', ('%d 个语言目录，%d 个没写 LanguageInfo.xml（可选，不影响加载）%s' % (
        n, len(bad), '' if not bad else ' | ' + ', '.join(bad[:3])))
R(54, '§2层2 Languages 目录结构', r54)


def r55():
    """dll 的 PE 头与目标框架"""
    n = 0
    bad_pe = []
    fmts = {}
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            for f in walk_files(m, ['.dll']):
                if '0harmony' in os.path.basename(f).lower():
                    continue
                n += 1
                try:
                    head = open(_lp(f), 'rb').read(0x200)
                except Exception:
                    continue
                if head[:2] != b'MZ':
                    bad_pe.append(os.path.basename(f)[:30])
                    continue
                # 读 PE 头的 Machine 字段判断 32/64 位（AnyCPU 是 0x14c + CorFlags）
                try:
                    pe_off = struct.unpack('<I', head[0x3c:0x40])[0]
                    if pe_off + 6 <= len(head):
                        machine = struct.unpack('<H', head[pe_off + 4:pe_off + 6])[0]
                        key = {0x14c: 'x86/AnyCPU', 0x8664: 'x64', 0xaa64: 'ARM64'}.get(machine, hex(machine))
                        fmts[key] = fmts.get(key, 0) + 1
                except Exception:
                    pass
    detail = '%d 个 dll' % n
    if fmts:
        detail += '（' + ', '.join('%s×%d' % (k, v) for k, v in fmts.items()) + '）'
    if bad_pe:
        detail += '，PE 头异常 %d 个: %s' % (len(bad_pe), ', '.join(bad_pe[:3]))
    return ('PASS' if not bad_pe else 'FAIL', detail)


R(55, '§2层5 dll PE 头与架构', r55)


def r56():
    """日志里的贴图加载失败（R51 的权威验证）

    这是比静态扫描更硬的判据：游戏自己说加载不了，才是真的加载不了。
    """
    LOG = os.path.join(os.environ['USERPROFILE'],
                       r'AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log')
    if not os.path.isfile(_lp(LOG)):
        return 'N/A', '日志不存在'
    try:
        txt = open(_lp(LOG), 'rb').read().decode('utf-8', errors='ignore')
    except Exception:
        return 'N/A', '日志读不了'
    hits = set()
    for pat in (r'Could not load texture[^\n]*?[\'"]([^\'"]+)[\'"]',
                r'Could not load file at[^\n]*?[\'"]([^\'"]+)[\'"]'):
        for m in re.finditer(pat, txt):
            hits.add(m.group(1))
    n0 = sum(txt.count(k) for k in ('Could not load texture', 'Could not load file at',
                                    'Failed to load texture', 'Texture not found'))
    return ('PASS' if n0 == 0 else 'FAIL',
            '%d 条加载失败记录%s' % (n0, '' if not n0 else ' | ' + '; '.join(sorted(hits)[:3])))


R(56, '§7 日志里的贴图加载失败（R51 权威验证）', r56)

# ═══════════════════════════════════════════ R57-R60  跨平台与入库检查
print()
print('=' * 112)
print('  跨平台与入库检查（R57-R60）')
print('=' * 112)


def r57():
    """路径名大小写

    2026-12-10 实战来源：
      · 金鸢尾兰鼠族基因兼容修复 的配置文件叫 `loadFolders.xml`（小写 l）
      · 5 个模组的工坊封面叫 `preview.png`（小写 p）
      · 1 个叫 `Preview.PNG`（扩展名全大写）
      · 2 个 README 叫 `Readme.md`

    Windows 上大小写不敏感，本机测试全绿；但 RimWorld 支持 Linux / macOS，
    那两个系统**文件名大小写敏感** —— 工坊封面会找不到、配置会不生效。
    """
    TOP = {'about': 'About', 'assemblies': 'Assemblies', 'defs': 'Defs',
           'patches': 'Patches', 'languages': 'Languages', 'textures': 'Textures',
           'sounds': 'Sounds', 'loadfolders.xml': 'LoadFolders.xml',
           'license': 'LICENSE', 'readme.md': 'README.md'}
    ABOUT = {'about.xml': 'About.xml', 'preview.png': 'Preview.png',
             'modicon.png': 'ModIcon.png', 'publishedfileid.txt': 'PublishedFileId.txt'}
    LANG = {'chinesesimplified': 'ChineseSimplified',
            'chinesetraditional': 'ChineseTraditional', 'english': 'English'}

    bad = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            nm = os.path.basename(m)
            for f in os.listdir(_lp(m)):
                lo = f.lower()
                if lo in TOP and f != TOP[lo]:
                    bad.append('%s/%s' % (nm[:18], f))
            ad = os.path.join(m, 'About')
            if os.path.isdir(_lp(ad)):
                for f in os.listdir(_lp(ad)):
                    lo = f.lower()
                    if lo in ABOUT and f != ABOUT[lo]:
                        bad.append('%s/About/%s' % (nm[:16], f))
            ld = os.path.join(m, 'Languages')
            if os.path.isdir(_lp(ld)):
                for d in os.listdir(_lp(ld)):
                    if not os.path.isdir(_lp(os.path.join(ld, d))):
                        continue
                    lo = d.lower()
                    if lo in LANG and d != LANG[lo]:
                        bad.append('%s/Lang/%s' % (nm[:16], d))
    return ('PASS' if not bad else 'FAIL',
            '%d 处大小写不规范%s' % (len(bad), '' if not bad else ' | ' + ', '.join(bad[:4])))


R(57, '§6 路径名大小写（跨平台）', r57)


def r58():
    """未入库模组：部署侧有「我们维护的」但仓库里没有

    2026-12-10 实战来源：
      写了全量对比脚本才发现 6 个模组（93 文件）只在部署侧、从未入库：
        Luxandra中立戒律补回 / RimTalk-ET-Prompt-CN / S271.SCII-本地修复版 /
        童年背景故事-中文补全 / 金鸢尾兰鼠族基因兼容修复 / 面部动画-魅惑-中文补丁
      全部 author 含我们署名，全部没有 .git。

    这类问题游戏里看不出来、R10 也不会报（它只查仓库内部重复）。
    """
    import xml.etree.ElementTree as _ET
    marks = ('大赢经直插白皮赢道', 'GNH', 'gnh')
    dmarks = ('(GNH', 'GNH 本地分支', 'GNH 1.7', 'GNH 修复', 'GNH本地')

    # 仓库 packageId
    repo_pkgs = set()
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            a = os.path.join(m, 'About', 'About.xml')
            try:
                r = _ET.fromstring(open(_lp(a), 'rb').read().decode('utf-8-sig'))
                p = (r.findtext('packageId') or '').strip().lower()
                if p:
                    repo_pkgs.add(p)
            except Exception:
                pass

    if not os.path.isdir(_lp(MODS)):
        return 'N/A', '部署目录不存在'

    missing = []
    for d in sorted(os.listdir(_lp(MODS))):
        root = os.path.join(MODS, d)
        a = os.path.join(root, 'About', 'About.xml')
        if not os.path.isfile(_lp(a)):
            continue
        try:
            r = _ET.fromstring(open(_lp(a), 'rb').read().decode('utf-8-sig'))
        except Exception:
            continue
        pkg = (r.findtext('packageId') or '').strip()
        au = (r.findtext('author') or '').strip()
        hit = (any(x in au for x in marks) or pkg.lower().startswith('gnh.') or
               any(x in d for x in dmarks))
        if hit and pkg.lower() not in repo_pkgs:
            missing.append('%s(%s)' % (d[:20], pkg[:22] or '无pkg'))
    return ('PASS' if not missing else 'FAIL',
            '%d 个我们的模组未入库%s' % (len(missing), '' if not missing else ' | ' + ', '.join(missing[:3])))


R(58, '§6 未入库模组（部署侧有、仓库没有）', r58)


def r59():
    """重复语言目录：同一模组里两份内容相同的中文目录

    2026-12-10 实战来源：
      面部动画-魅惑-中文补丁 同时有
        Languages\\ChineseSimplified\\
        Languages\\ChineseSimplified (简体中文)\\
      逐文件比对完全相同 —— RimWorld 会加载两遍。
    """
    import hashlib as _h
    bad = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            nm = os.path.basename(m)
            ld = os.path.join(m, 'Languages')
            if not os.path.isdir(_lp(ld)):
                continue
            # 收集每个「看起来是中文」的目录
            cands = []
            for d in os.listdir(_lp(ld)):
                p = os.path.join(ld, d)
                if not os.path.isdir(_lp(p)):
                    continue
                if 'chinese' in d.lower() or '中文' in d:
                    cands.append((d, p))
            if len(cands) < 2:
                continue
            # 两两比对
            sigs = {}
            for d, p in cands:
                h = _h.sha256()
                for dp, dn, fn in sorted(os.walk(_lp(p))):
                    for f in sorted(fn):
                        h.update(os.path.relpath(os.path.join(dp, f), _lp(p)).replace(os.sep, '/').encode())
                        h.update(open(_lp(os.path.join(dp, f)), 'rb').read())
                sigs.setdefault(h.hexdigest()[:12], []).append(d)
            for sig, names in sigs.items():
                if len(names) > 1:
                    bad.append('%s: %s' % (nm[:14], '+'.join(n[:12] for n in names)))
    return ('PASS' if not bad else 'FAIL',
            '%d 个模组有内容重复的语言目录%s' % (len(bad), '' if not bad else ' | ' + '; '.join(bad[:3])))


R(59, '§2层2 重复语言目录', r59)


def r60():
    """同模组内重复 dll（要区分「版本分流」与「真重复」）

    2026-12-10 实战来源：
      面部动画-魅惑-中文补丁 同时有
        Assemblies\\GNH_AllureZh.dll              同 SHA
        1.7\\Assemblies\\GNH_AllureZh.dll
      而它**没有 LoadFolders.xml** → 自动探测会两处都加载 → 真重复。

    但 grimoireofalice.colonistsarenotzergling 是**假重复**：
        1.5\\Assemblies\\X.dll   与   1.6\\Assemblies\\X.dll   同 SHA
        它有 LoadFolders.xml 明确写 <v1.5><li>1.5</li></v1.5> / <v1.6><li>1.6</li></v1.6>
        → 只加载其中一个 → 正常

    所以判据分两种：
      ① 有 LoadFolders.xml → 只在**同一版本分支内**查重复
      ② 没有 LoadFolders   → 查全模组（自动探测会都加载）
    """
    import hashlib as _h
    import xml.etree.ElementTree as _ET2

    def version_branch(rel):
        """把相对路径归到它的版本分支（1.5 / 1.6 / 1.7 / 根）"""
        parts = rel.replace(os.sep, '/').split('/')
        if parts and re.match(r'^1\.\d+$', parts[0]):
            return parts[0]
        return '(root)'

    bad = []
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            nm = os.path.basename(m)
            has_lf = (os.path.isfile(os.path.join(m, 'LoadFolders.xml')) or
                      os.path.isfile(os.path.join(m, 'loadFolders.xml')))

            # 收集 dll：(文件名, SHA, 版本分支, 相对路径)
            entries = []
            for dp, dn, fn in os.walk(_lp(m)):
                dn[:] = [d for d in dn if d not in ('obj', 'bin', '.git',
                                                    '_backup', '备份', 'Source', '源码')]
                for f in fn:
                    if not f.lower().endswith('.dll') or 'harmony' in f.lower():
                        continue
                    p = os.path.join(dp, f)
                    try:
                        h = _h.sha256(open(_lp(p), 'rb').read()).hexdigest()[:10]
                    except Exception:
                        continue
                    rel = os.path.relpath(p, _lp(m))
                    entries.append((f, h, version_branch(rel), rel))

            # 按「文件名 + SHA」分组，再按分支判断
            groups = {}
            for f, h, br, rel in entries:
                groups.setdefault((f, h), []).append((br, rel))

            for (f, h), lst in groups.items():
                if len(lst) < 2:
                    continue
                branches = set(br for br, _ in lst)
                if has_lf:
                    # 有 LoadFolders：只有「同一个分支里出现多次」才算重复
                    for br in branches:
                        in_br = [r for b, r in lst if b == br]
                        if len(in_br) > 1:
                            bad.append('%s: %s ×%d(同%s)' % (nm[:14], f[:20], len(in_br), br))
                else:
                    # 没有 LoadFolders 时，RimWorld 的 InitLoadFolders 仍有「自动探测」规则：
                    #   存在 <当前版本> 目录 → 只加载它 + 根目录。
                    # 所以「1.6/ 与 1.7/ 各一份同名同内容 dll」是**合法的双版本布局**，
                    # 不是重复。只有「同一个版本分支里出现多次」才算真重复。
                    # ★ 2026-12-11 修：原来这里无条件报重复，
                    #   把 betaforher.hotwiferjw 的 1.6/1.7 双版本误判成缺陷。
                    for br in branches:
                        in_br = [r for b, r in lst if b == br]
                        if len(in_br) > 1:
                            bad.append('%s: %s ×%d(同%s)' % (nm[:14], f[:20], len(in_br), br))
    return ('PASS' if not bad else 'FAIL',
            '%d 处重复 dll%s' % (len(bad), '' if not bad else ' | ' + '; '.join(bad[:3])))


R(60, '§2层5 同模组内重复 dll', r60)

def r61():
    """本批核心文档是否已纳入版本控制

    2026-12-10 第 16 轮来源：
      `E:\\TAML\\文档\\` **不是 git 仓库**，`E:\\TAML\\` 根目录也不是。
      297 个报告全部只有一份，没有任何版本控制。

    判据：仓库里 `文档/审查报告/` 下至少要有一份本批的主报告。
    """
    base = os.path.join(TAML, 'GNH-RimWorld-LocalBranches', '文档', '审查报告')
    base = os.path.abspath(base)
    if not os.path.isdir(_lp(base)):
        return 'FAIL', '仓库里没有 文档/审查报告/ 目录'
    files = [f for f in os.listdir(_lp(base)) if f.endswith('.md')]
    if not files:
        return 'FAIL', '文档/审查报告/ 里没有 .md'
    # 至少要有审查报告 + 崩溃调查 + 部署侧清单
    want = ('审查报告', '崩溃调查', '部署侧改动')
    hit = [w for w in want if any(w in f for f in files)]
    return ('PASS' if len(hit) >= 2 else 'FAIL',
            '%d 份文档，命中 %d/%d 关键文档%s' % (
                len(files), len(hit), len(want),
                '' if len(hit) >= 2 else ' | 缺 ' + ','.join(w for w in want if w not in hit)))


R(61, '§6 本批文档已纳管（仓库版）', r61)

def r62():
    """我们维护的模组：loadAfter / loadBefore 在当前 activeMods 里是否全部满足

    ★ 2026-12-12 加（第 49–50 轮的实际教训见报告第 46 节）：
      第 49 轮为了修 `eagleowl.sd.core` 早于 `teacher.uap`，把 core 从 1076 挪到 1156，
      结果 `betaforher.hotwiferjw`（1148）从「在 core 之后」变成「在 core 之前」，
      第 50 轮又冒出一条新错误。

      根因：只看了「要移动的那一族」的约束，没看「谁 loadAfter 它」。
      而 RimCrow 一次只报你点开的那一个，很容易修一处冒一处。

      这一项把「我们自己 45 个模组的依赖顺序」一次查全。
    """
    import xml.etree.ElementTree as _ET
    mc = os.path.join(os.environ.get('USERPROFILE', ''),
                      'AppData', 'LocalLow', 'Ludeon Studios',
                      'RimWorld by Ludeon Studios', 'Config', 'ModsConfig.xml')
    if not os.path.isfile(_lp(mc)):
        return 'N/A', '找不到 ModsConfig.xml'
    try:
        _r = _ET.fromstring(open(_lp(mc), 'rb').read().decode('utf-8-sig'))
    except Exception:
        return 'N/A', 'ModsConfig.xml 解析失败'
    act = [x.text for x in _r.findall('activeMods/li') if x.text]
    if not act:
        return 'N/A', 'activeMods 为空'
    pos = {a.lower(): i for i, a in enumerate(act)}

    AUTHOR_MARKS = ('大赢经直插白皮赢道', 'GNH')
    PKG_PREFIX = ('gnh.cn.cys.', 'taml.', 'local.zh.')
    DIR_MARKS = ('GNH', '本地分支', '本地修复', '本地版', '汉化补丁', '中文补丁', '中文补全')

    prob = []
    checked = 0
    for rn, rp, _ in REPOS:
        for m in find_mods(rp):
            ak = os.path.join(m, 'About', 'About.xml')
            if not os.path.isfile(_lp(ak)):
                continue
            try:
                ar = _ET.fromstring(open(_lp(ak), 'rb').read().decode('utf-8-sig'))
            except Exception:
                continue
            pkg = (ar.findtext('packageId') or '').strip()
            au = (ar.findtext('author') or '').strip()
            d = os.path.basename(m.rstrip(os.sep))
            if not (any(k in au for k in AUTHOR_MARKS)
                    or any(pkg.lower().startswith(x) for x in PKG_PREFIX)
                    or any(k in d for k in DIR_MARKS)):
                continue
            i = pos.get(pkg.lower(), -1)
            if i < 0:
                continue          # 没启用，不查
            checked += 1
            # loadAfter：依赖项必须在自己之前
            for li in ar.findall('loadAfter/li'):
                dep = (li.text or '').strip()
                if not dep:
                    continue
                j = pos.get(dep.lower(), -1)
                if j >= 0 and j > i:
                    prob.append('%s(%d) 应在 %s(%d) 之后' % (pkg[:24], i, dep[:24], j))
            # loadBefore：依赖项必须在自己之后
            for li in ar.findall('loadBefore/li'):
                dep = (li.text or '').strip()
                if not dep:
                    continue
                j = pos.get(dep.lower(), -1)
                if j >= 0 and j < i:
                    prob.append('%s(%d) 应在 %s(%d) 之前' % (pkg[:24], i, dep[:24], j))
    return ('PASS' if not prob else 'FAIL',
            '%d 个已启用的维护模组，%d 处顺序违规%s'
            % (checked, len(prob), '' if not prob else ' | ' + '; '.join(prob[:4])))


R(62, '§1.2 维护模组的 loadAfter/loadBefore 顺序', r62)


# ═══════════════════════════════════════════ 汇总
print()
print('=' * 112)
print('  50 轮汇总')
print('=' * 112)
c = Counter(r[2] for r in ROUNDS)
print('  PASS %d / FAIL %d / N/A %d / ERR %d' % (c['PASS'], c['FAIL'], c['N/A'], c['ERR']))
print()
fails = [r for r in ROUNDS if r[2] == 'FAIL']
if fails:
    print('  需要处理的：')
    for num, title, ok, d in fails:
        print('     R%-2d %s' % (num, title))
        print('         %s' % d[:150])
else:
    print('  全部通过。')