namespace DiceTycoon.Shared.Protocol
{
    /// <summary>错误码。0 表示成功；新增时只能追加，不能改已有编号。</summary>
    public enum ErrorCode
    {
        Ok = 0,
        Unknown = 1,

        // 连接 / 登录
        VersionMismatch = 10,
        TokenInvalid = 11,
        NotLoggedIn = 12,
        RateLimited = 13,

        // 匹配 / 选角
        AlreadyInQueue = 20,
        AlreadyInGame = 21,
        InvalidMap = 22,
        NotInQueue = 23,
        CharacterTaken = 24,
        CharSelectClosed = 25,
        InvalidCharacter = 26,

        // 对局
        GameNotFound = 30,
        NotInGame = 31,
        NotYourTurn = 32,
        InvalidPhase = 33,
        NotEnoughCash = 34,
        InvalidTarget = 35,
        CardNotUsable = 36,
        SkillAlreadyUsed = 37,
        NotOwner = 38,
        CannotUpgrade = 39,
        AlreadyUpgradedThisTurn = 40,
        WrongTile = 41,
        InvalidIntent = 42,
    }
}
