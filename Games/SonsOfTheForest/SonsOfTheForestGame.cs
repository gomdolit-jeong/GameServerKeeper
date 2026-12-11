using GameServerKeeper.Core.Config;
using GameServerKeeper.Core.Games;
using GameServerKeeper.Core.Logging;
using GameServerKeeper.Core.Services;

namespace GameServerKeeper.Games.SonsOfTheForest;

/// <summary>Sons of the Forest 전용 설정 (현재는 추가 항목 없음)</summary>
public sealed class SonsOfTheForestSettings : GameSettings
{
    public override string GameId => SonsOfTheForestGame.Id;
}

/// <summary>
/// Sons of the Forest 어댑터. RCON·콘솔 명령이 없어서 공지·저장 명령은 지원하지 않고,
/// 콘솔에 Ctrl+C 를 보내 종료를 요청한다. (종료 시 저장 여부는 미확인이라 자동 저장 주기에 의존)
/// </summary>
public sealed class SonsOfTheForestAdapter : GameServerAdapterBase
{
    private const string Src = "SonsOfTheForest";

    public SonsOfTheForestAdapter(IAppLog log) : base(log) { }

    public override GameCapabilities Capabilities => GameCapabilities.GracefulShutdown;

    public override Task<bool> RequestShutdownAsync(int serverPid, CancellationToken ct)
    {
        try
        {
            var ok = ConsoleCtrl.SendCtrlC(serverPid);
            if (!ok) Log.Warn(Src, "Ctrl+C 전송 실패 (콘솔 프로세스가 아니거나 접근 불가)");
            return Task.FromResult(ok);
        }
        catch (Exception ex)
        {
            Log.Warn(Src, $"종료 요청 실패: {ex.Message}");
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// 공식 StartSOTFDedicated.bat 은 실행 전에 steam_appid.txt(게임 본편 AppID 1326470)를 만든다.
    /// exe 를 직접 실행하므로 서버 시작 직전(인자 구성 시점)에 같은 파일을 보장한다.
    /// </summary>
    public override string BuildArguments(string baseArguments)
    {
        try
        {
            var dir = Path.GetDirectoryName(Profile.ServerExePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var file = Path.Combine(dir, "steam_appid.txt");
                if (!File.Exists(file)) File.WriteAllText(file, SteamGameAppId);
            }
        }
        catch (Exception ex)
        {
            Log.Warn(Src, $"steam_appid.txt 생성 실패: {ex.Message}");
        }
        return baseArguments;
    }

    private const string SteamGameAppId = "1326470";

    public override IEnumerable<string> CheckConfiguration()
    {
        if (!File.Exists(Profile.ServerExePath))
            yield return $"서버 실행 파일이 없습니다: {Profile.ServerExePath} (먼저 '업데이트'로 서버를 내려받으세요)";
    }
}

public static class SonsOfTheForestGame
{
    public const string Id = "sonsoftheforest";
    private const int AppId = 2465200;

    public static readonly GameDefinition Definition = new()
    {
        GameId = Id,
        DisplayName = "Sons of the Forest",
        Description = "Ctrl+C로 종료를 요청해요. 인게임 공지·저장 명령은 없어서 자동 저장 주기에 의존해요. " +
                      "크래시 복구·메모리 재시작·백업·업데이트·정기 재시작을 지원해요.",
        SettingsNote = "서버 설정은 userdata 폴더의 dedicatedserver.cfg(JSON)에서 바꿔요(서버를 처음 한 번 켜면 생겨요). " +
                       "종료 시 저장이 보장되지 않으니 SaveInterval(초)을 짧게 잡아 두세요. " +
                       "관리자는 ownerswhitelist.txt에 SteamID64를 적어요. 포트는 UDP 8766·27016·9700을 열어 주세요.",
        SettingsType = typeof(SonsOfTheForestSettings),
        CreateAdapter = log => new SonsOfTheForestAdapter(log),
        ExeFileNames = ["SonsOfTheForestDS.exe"],
        DefaultAppId = AppId,
        CreateProfile = CreateProfile,
    };

    private static ServerProfile CreateProfile(string? exePath)
    {
        var install = string.IsNullOrWhiteSpace(exePath)
            ? @"D:\Steam_Dedicated_Server\SonsOfTheForest"
            : Path.GetDirectoryName(Path.GetFullPath(exePath))!.TrimEnd('\\');
        var parent = Path.GetDirectoryName(install) ?? install;
        // 기본 위치(AppData\LocalLow) 대신 설치 폴더 아래에 설정·세이브를 모아 백업하기 쉽게 한다
        var userData = Path.Combine(install, "userdata");

        return new ServerProfile
        {
            Name = "Sons of the Forest",
            Game = new SonsOfTheForestSettings(),
            AppId = AppId,
            ServerInstallDir = install,
            ServerExePath = Path.Combine(install, "SonsOfTheForestDS.exe"),
            ServerArguments = $"-userdatapath \"{userData}\"",
            SaveDir = userData,
            BackupDir = Path.Combine(parent, "Backups"),
            BackupPrefix = "SonsOfTheForest_Backup",
            MemoryThresholdGB = 8.0,
            ShutdownCountdown = "",
        };
    }
}
