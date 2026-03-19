import argparse
import os
import shutil
import subprocess
import sys


def _run(cmd: list[str], *, cwd: str | None = None) -> None:
    print("+", " ".join(cmd))
    subprocess.check_call(cmd, cwd=cwd)


def _is_admin() -> bool:
    if os.name != "nt":
        return False
    try:
        import ctypes

        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


def _ensure_windows() -> None:
    if os.name != "nt":
        raise SystemExit("此脚本仅支持 Windows。")


def _quote_binpath(exe_path: str) -> str:
    # sc.exe 要求：binPath= 后面是一个整体字符串；含空格需加引号
    # 传参时要把引号作为字符串内容传入 subprocess
    return f'"{exe_path}"'


def _default_repo_root() -> str:
    return os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))


def publish(repo_root: str, out_dir: str, runtime: str, configuration: str) -> None:
    _ensure_windows()
    if shutil.which("dotnet") is None:
        raise SystemExit("未找到 dotnet，请先安装 .NET SDK。")

    os.makedirs(out_dir, exist_ok=True)
    csproj = os.path.join(repo_root, "CraneService.csproj")
    if not os.path.exists(csproj):
        raise SystemExit(f"未找到 {csproj}，请在 CraneService 仓库内运行。")

    _run(
        [
            "dotnet",
            "publish",
            csproj,
            "-c",
            configuration,
            "-r",
            runtime,
            "--self-contained",
            "true",
            "-p:PublishSingleFile=true",
            "-o",
            out_dir,
        ],
        cwd=repo_root,
    )


def create_service(service_name: str, display_name: str, exe_path: str, auto_start: bool) -> None:
    _ensure_windows()
    if not _is_admin():
        raise SystemExit("请用“管理员权限”运行此脚本（创建/删除服务需要管理员权限）。")

    if shutil.which("sc.exe") is None:
        raise SystemExit("未找到 sc.exe（Windows 系统组件），请确认当前环境为 Windows。")

    start_mode = "auto" if auto_start else "demand"
    _run(
        [
            "sc.exe",
            "create",
            service_name,
            f'binPath= {_quote_binpath(exe_path)}',
            f"start= {start_mode}",
            f'DisplayName= "{display_name}"',
        ]
    )


def set_failure_restart(service_name: str, reset_seconds: int, restart_delays_ms: list[int]) -> None:
    _ensure_windows()
    if not _is_admin():
        raise SystemExit("请用“管理员权限”运行此脚本（配置服务失败策略需要管理员权限）。")

    actions = "/".join([f"restart/{d}" for d in restart_delays_ms])
    _run(["sc.exe", "failure", service_name, f"reset= {reset_seconds}", f"actions= {actions}"])


def start(service_name: str) -> None:
    _ensure_windows()
    if not _is_admin():
        raise SystemExit("请用“管理员权限”运行此脚本（启动/停止服务建议管理员权限）。")
    _run(["sc.exe", "start", service_name])


def stop(service_name: str) -> None:
    _ensure_windows()
    if not _is_admin():
        raise SystemExit("请用“管理员权限”运行此脚本（启动/停止服务建议管理员权限）。")
    _run(["sc.exe", "stop", service_name])


def status(service_name: str) -> None:
    _ensure_windows()
    _run(["sc.exe", "query", service_name])


def uninstall(service_name: str) -> None:
    _ensure_windows()
    if not _is_admin():
        raise SystemExit("请用“管理员权限”运行此脚本（删除服务需要管理员权限）。")

    # 尝试停止（忽略错误）
    try:
        _run(["sc.exe", "stop", service_name])
    except Exception:
        pass
    _run(["sc.exe", "delete", service_name])


def main() -> None:
    parser = argparse.ArgumentParser(description="CraneService Windows 开机自启（服务）安装脚本")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_pub = sub.add_parser("publish", help="发布到指定目录（生成独立 exe）")
    p_pub.add_argument("--out", default=r"C:\CraneService", help="发布目录（默认 C:\\CraneService）")
    p_pub.add_argument("--runtime", default="win-x64", help="RID（默认 win-x64）")
    p_pub.add_argument("--configuration", default="Release", help="配置（默认 Release）")
    p_pub.add_argument("--repo", default=_default_repo_root(), help="仓库根目录（默认自动推断）")

    p_install = sub.add_parser("install", help="创建 Windows 服务（开机自启）")
    p_install.add_argument("--name", default="CraneService", help="服务名（默认 CraneService）")
    p_install.add_argument("--display", default="CraneService", help="显示名（默认 CraneService）")
    p_install.add_argument("--exe", default=r"C:\CraneService\CraneService.exe", help="exe 路径")
    p_install.add_argument("--auto", action="store_true", default=True, help="开机自启（默认 true）")
    p_install.add_argument("--no-auto", dest="auto", action="store_false", help="不自启（手动启动）")
    p_install.add_argument("--with-failure-restart", action="store_true", default=True, help="配置失败自动重启（默认 true）")
    p_install.add_argument("--no-failure-restart", dest="with_failure_restart", action="store_false", help="不配置失败重启")

    p_start = sub.add_parser("start", help="启动服务")
    p_start.add_argument("--name", default="CraneService")

    p_stop = sub.add_parser("stop", help="停止服务")
    p_stop.add_argument("--name", default="CraneService")

    p_status = sub.add_parser("status", help="查看服务状态")
    p_status.add_argument("--name", default="CraneService")

    p_un = sub.add_parser("uninstall", help="删除服务")
    p_un.add_argument("--name", default="CraneService")

    args = parser.parse_args()

    if args.cmd == "publish":
        publish(args.repo, args.out, args.runtime, args.configuration)
        return

    if args.cmd == "install":
        if not os.path.exists(args.exe):
            raise SystemExit(f"未找到 exe：{args.exe}。请先运行 publish，或检查 --exe 路径。")
        create_service(args.name, args.display, args.exe, args.auto)
        if args.with_failure_restart:
            set_failure_restart(args.name, reset_seconds=86400, restart_delays_ms=[5000, 5000, 5000])
        return

    if args.cmd == "start":
        start(args.name)
        return

    if args.cmd == "stop":
        stop(args.name)
        return

    if args.cmd == "status":
        status(args.name)
        return

    if args.cmd == "uninstall":
        uninstall(args.name)
        return

    raise SystemExit("未知命令。")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as e:
        raise SystemExit(e.returncode)
