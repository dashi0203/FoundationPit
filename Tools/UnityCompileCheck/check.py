#!/usr/bin/env python3
"""
不开 Unity 的编译检查：按 asmdef 把 Assets/Scripts 拆成和 Unity 一样的程序集，按依赖顺序逐个编译。
  - 每个程序集只拿到它 asmdef 里声明的引用（漏写引用会报错，和 Unity 一样）
  - noEngineReferences = true 的程序集不给 UnityEngine（误用会报错）
  - 运行时程序集对照 UnityEngine.Modules 2021.3；编辑器程序集（includePlatforms: Editor）对照 Unity 2021.1 SDK 的 UnityEngine + UnityEditor
  - FoundationPit.Game 在"有新 Input System"和"只有旧输入"两种宏定义下各编一次（新输入用 InputSystemStub.cs 签名桩）
用法：python3 Tools/UnityCompileCheck/check.py   （需要 .NET 8 SDK，首次运行从 nuget.org 下载引用程序集）
"""
import json, os, subprocess, sys, urllib.request, zipfile, glob, shutil

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
SCRIPTS = os.path.join(ROOT, 'Assets', 'FoundationPit', 'Scripts')
CACHE = os.path.join(HERE, '.cache')

PKGS = {
    'modules': 'https://api.nuget.org/v3-flatcontainer/unityengine.modules/2021.3.33/unityengine.modules.2021.3.33.nupkg',
    'sdk': 'https://api.nuget.org/v3-flatcontainer/unity3d.sdk/2021.1.14.1/unity3d.sdk.2021.1.14.1.nupkg',
}

def fetch():
    for name, url in PKGS.items():
        d = os.path.join(CACHE, name)
        if os.path.isdir(d):
            continue
        os.makedirs(d)
        z = os.path.join(d, 'pkg.zip')
        print('下载', url)
        urllib.request.urlretrieve(url, z)
        zipfile.ZipFile(z).extractall(d)

def engine_refs(profile):
    if profile == 'editor':
        return [os.path.join(CACHE, 'sdk', 'lib', 'UnityEngine.dll'), os.path.join(CACHE, 'sdk', 'lib', 'UnityEditor.dll')]
    return sorted(glob.glob(os.path.join(CACHE, 'modules', 'lib', 'net45', '*.dll')))

def load_asmdefs():
    defs = {}
    for p in glob.glob(os.path.join(SCRIPTS, '**', '*.asmdef'), recursive=True):
        d = json.load(open(p, encoding='utf-8'))
        d['dir'] = os.path.dirname(p)
        defs[d['name']] = d
    # 每个 .cs 归属离它最近的 asmdef 目录
    dirs = sorted((d['dir'] for d in defs.values()), key=len, reverse=True)
    files = {n: [] for n in defs}
    for f in glob.glob(os.path.join(SCRIPTS, '**', '*.cs'), recursive=True):
        owner = next((d for d in dirs if f.startswith(d + os.sep)), None)
        if owner is None:
            print('警告：不属于任何 asmdef（Unity 会放进 Assembly-CSharp）：', f)
            continue
        name = next(n for n, d in defs.items() if d['dir'] == owner)
        files[name].append(f)
    return defs, files

def csproj(name, sources, refs, defines):
    items = '\n'.join(f'    <Compile Include="{s}" />' for s in sources)
    rs = '\n'.join(f'    <Reference Include="{r}" Private="false" />' for r in refs)
    return f'''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net472</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <AssemblyName>{name}</AssemblyName>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <DefineConstants>{";".join(defines)}</DefineConstants>
    <NoWarn>CS1701;CS1702</NoWarn>
    <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />
{items}
{rs}
  </ItemGroup>
</Project>
'''

def build(tag, name, sources, refs, defines):
    d = os.path.join(CACHE, 'build', tag, name)
    os.makedirs(d, exist_ok=True)
    open(os.path.join(d, name + '.csproj'), 'w').write(csproj(name, sources, refs, defines))
    out = os.path.join(d, 'out')
    r = subprocess.run(['dotnet', 'build', '-nologo', '-v:q', '-o', out, d], capture_output=True, text=True)
    lines = sorted(set(l.strip() for l in r.stdout.splitlines() if (' error ' in l or ' warning CS' in l)))
    ok = r.returncode == 0
    print(f'  [{tag}] {name}: {"OK" if ok else "FAILED"}' + (f'（{len(lines)} 条）' if lines else ''))
    for l in lines:
        print('     ', l.replace(ROOT + os.sep, ''))
    return os.path.join(out, name + '.dll') if ok else None, ok

def main():
    fetch()
    stub_dll, ok = build('stub', 'Unity.InputSystem', [os.path.join(HERE, 'InputSystemStub.cs')], engine_refs('runtime'), [])
    if not ok:
        return 1
    defs, files = load_asmdefs()

    def order(names):
        seen, out = set(), []
        def visit(n):
            if n in seen or n not in defs:
                return
            seen.add(n)
            for r in defs[n].get('references', []):
                visit(r)
            out.append(n)
        for n in names:
            visit(n)
        return out

    failures = 0
    editor = {n for n, d in defs.items() if 'Editor' in d.get('includePlatforms', [])}
    passes = [
        ('runtime+newinput', 'runtime', ['FOUNDATIONPIT_INPUT_SYSTEM', 'ENABLE_INPUT_SYSTEM'], [n for n in defs if n not in editor]),
        ('runtime+oldinput', 'runtime', ['ENABLE_LEGACY_INPUT_MANAGER'], [n for n in defs if n not in editor]),
        ('editor', 'editor', ['UNITY_EDITOR'], sorted(editor)),
    ]
    for tag, profile, defines, roots in passes:
        print(f'== {tag}')
        built = {}
        for n in order(roots):
            d = defs[n]
            urp = [r for r in d.get('references', []) if r.startswith('Unity.RenderPipelines.')]
            if urp:
                # 云端没有 URP 包的程序集，这类程序集（渲染特性）只能在 Unity 里检查
                print(f'  [{tag}] {n}: 引用了 {", ".join(urp)}，云端没有 URP，跳过（要在 Unity 里确认）')
                built[n] = None
                continue
            refs = [] if d.get('noEngineReferences') else engine_refs(profile)
            for r in d.get('references', []):
                if r == 'Unity.InputSystem':
                    if 'FOUNDATIONPIT_INPUT_SYSTEM' in defines:
                        refs.append(stub_dll)
                    continue
                if r not in defs:
                    print(f'  [{tag}] {n}: 引用了不存在的程序集 {r}（Unity 里会是警告）')
                    continue
                if r not in built or built[r] is None:
                    print(f'  [{tag}] {n}: 依赖 {r} 没编过，跳过')
                    failures += 1
                    break
                refs.append(built[r])
            else:
                dll, ok = build(tag, n, files[n], refs, defines)
                built[n] = dll
                failures += 0 if ok else 1
    print('ALL ASSEMBLIES COMPILE' if failures == 0 else f'{failures} ASSEMBLY BUILD(S) FAILED')
    return 0 if failures == 0 else 1

if __name__ == '__main__':
    sys.exit(main())
