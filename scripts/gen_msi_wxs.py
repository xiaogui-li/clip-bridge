#!/usr/bin/env python3
"""
扫描解压目录生成 WiX v6 源文件（.wxs），把全部文件纳入 MSI 安装。
每个文件用「相对路径 + 固定命名空间」派生稳定 GUID，保证重复打包组件标识不变。
组件统一放在 ComponentGroup 中，通过 Directory 属性指定目标目录，避免重复定义。
@author xiaogui
@since 2026-11-30 23:28:00
"""
import argparse
import os
import uuid

NAMESPACE = uuid.uuid5(uuid.UUID("6ba7b811-9dad-11d1-80b4-00c04fd430c8"), "clipbridge-msi")


def stable_guid(relative_path: str) -> str:
    value = uuid.uuid5(NAMESPACE, relative_path.replace("\\", "/"))
    return "{" + str(value).upper() + "}"


def component_id(relative_path: str) -> str:
    return "F" + stable_guid(relative_path)[1:-1].replace("-", "")


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate WiX source from a directory")
    parser.add_argument("--source", required=True, help="portable 目录绝对路径")
    parser.add_argument("--output", required=True, help="输出 .wxs 路径")
    parser.add_argument("--version", default=None, help="三段式产品版本；不传时读取仓库根 VERSION 文件")
    parser.add_argument("--arch", default="x64", help="目标架构")
    parser.add_argument("--icon", required=True, help="图标 .ico 绝对路径")
    args = parser.parse_args()

    version = args.version
    if not version:
        version_file = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "VERSION")
        with open(version_file, encoding="utf-8") as handle:
            version = handle.read().strip()
    args.version = version

    source = os.path.abspath(args.source)
    if not os.path.isdir(source):
        raise SystemExit(f"source directory not found: {source}")

    files = []
    for root, _dirs, names in os.walk(source):
        for name in names:
            full = os.path.join(root, name)
            rel = os.path.relpath(full, source).replace("\\", "/")
            files.append((rel, full))
    files.sort(key=lambda item: item[0])
    if not any(rel.lower() == "clipbridge.exe" for rel, _ in files):
        raise SystemExit("clipbridge.exe not found in source directory")

    seen_dirs = set()
    for rel, _full in files:
        parts = rel.split("/")
        for depth in range(1, len(parts)):
            seen_dirs.add("/".join(parts[:depth]))
    dir_ids = {"": "INSTALLFOLDER"}
    for idx, directory in enumerate(sorted(seen_dirs)):
        dir_ids[directory] = f"MSIDIR{idx + 1:02d}"

    def target_dir(rel: str) -> str:
        parent = rel.rsplit("/", 1)[0] if "/" in rel else ""
        return dir_ids[parent]

    lines = []
    add = lines.append
    add("<?xml version=\"1.0\" encoding=\"utf-8\"?>")
    add("<Wix xmlns=\"http://wixtoolset.org/schemas/v4/wxs\">")
    add(f"  <Package Name=\"ClipBridge\" Language=\"2052\" Version=\"{args.version}\" Manufacturer=\"xiaogui\"")
    add("           UpgradeCode=\"{340F11EA-97B0-4942-8533-3EF2097FC720}\"")
    add("           InstallerVersion=\"200\" Compressed=\"yes\" Scope=\"perMachine\">")
    add("    <MediaTemplate EmbedCab=\"yes\" CompressionLevel=\"high\" />")
    add("    <MajorUpgrade DowngradeErrorMessage=\"已安装更新版本的 ClipBridge。\" />")
    add("    <Property Id=\"ARPPRODUCTICON\" Value=\"AppIcon\" />")
    add(f"    <Icon Id=\"AppIcon\" SourceFile=\"{args.icon}\" />")
    add("    <StandardDirectory Id=\"ProgramFiles6432Folder\">")
    add("      <Directory Id=\"INSTALLFOLDER\" Name=\"ClipBridge\">")

    def parent_of(path: str) -> str:
        return path.rsplit("/", 1)[0] if "/" in path else ""

    def emit_directory(parent: str, prefix: str) -> None:
        children = sorted(d for d in seen_dirs if parent_of(d) == parent)
        for child in children:
            name = child.rsplit("/", 1)[-1]
            add(f"{prefix}<Directory Id=\"{dir_ids[child]}\" Name=\"{name}\">")
            emit_directory(child, prefix + "  ")
            add(f"{prefix}</Directory>")

    emit_directory("", "      ")
    add("      </Directory>")
    add("    </StandardDirectory>")
    add("    <Feature Id=\"Main\" Title=\"ClipBridge\" Level=\"1\" ConfigurableDirectory=\"INSTALLFOLDER\">")
    add("      <ComponentGroupRef Id=\"AppShortcutGroup\" />")
    add("      <ComponentGroupRef Id=\"AppFiles\" />")
    add("    </Feature>")
    # 主程序 exe：独立文件组件
    main_exe = next((rel, full) for rel, full in files if rel.lower() == "clipbridge.exe")
    add("    <ComponentGroup Id=\"AppShortcutGroup\">")
    add("      <Component Id=\"AppExeComponent\" Guid=\"{0B4C7E61-5F2A-4B8D-9E31-7C6D5A4F3E21}\" Directory=\"INSTALLFOLDER\">")
    add(f"        <File Id=\"AppExe\" Name=\"clipbridge.exe\" Source=\"{main_exe[1]}\" KeyPath=\"yes\" />")
    add("      </Component>")
    # 开始菜单快捷方式：独立组件，HKCU 注册表键作 KeyPath，满足 ICE43/ICE57
    add("      <Component Id=\"AppShortcut\" Guid=\"{6D1E9C42-8A73-4F15-B0C6-2E5F9A8B7D34}\" Directory=\"INSTALLFOLDER\">")
    add("        <Shortcut Id=\"StartMenuShortcut\" Directory=\"ProgramMenuFolder\" Name=\"ClipBridge\"")
    add("                  WorkingDirectory=\"INSTALLFOLDER\" Icon=\"AppIcon\" />")
    add("        <RegistryKey Root=\"HKCU\" Key=\"Software\\ClipBridge\\Shortcut\">")
    add("          <RegistryValue Name=\"StartMenu\" Type=\"integer\" Value=\"1\" KeyPath=\"yes\" />")
    add("        </RegistryKey>")
    add("      </Component>")
    add("    </ComponentGroup>")

    add("    <ComponentGroup Id=\"AppFiles\">")
    for rel, full in files:
        if rel.lower() == "clipbridge.exe":
            continue
        cid = component_id(rel)
        fname = rel.rsplit("/", 1)[-1]
        add(f"      <Component Id=\"{cid}\" Guid=\"{stable_guid(rel)}\" Directory=\"{target_dir(rel)}\">")
        add(f"        <File Id=\"File_{cid}\" Name=\"{fname}\" Source=\"{full}\" KeyPath=\"yes\" />")
        add("      </Component>")
    add("    </ComponentGroup>")
    add("  </Package>")
    add("</Wix>")

    with open(args.output, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    print(f"generated {args.output} with {len(files)} files")


if __name__ == "__main__":
    main()
