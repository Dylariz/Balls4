namespace Balls4.Backrooms;

/// <summary>Глобальные константы сцены — единая точка настройки геометрии и физики.</summary>
internal static class World
{
    /// <summary>Полуразмер комнаты-куба (расстояние от центра до стены). 4× прежнего.</summary>
    public const float RoomHalfSize = 30.0f;

    /// <summary>Радиус коллизии мяча.</summary>
    public const float BallRadius = 1f / 3f;

    /// <summary>Визуальный масштаб модели мяча относительно авто-масштаба.</summary>
    public const float BallVisualScale = 1f / 3f;

    /// <summary>Ускорение свободного падения (ед/с²).</summary>
    public const float Gravity = 9.8f;

    /// <summary>Сила, прикладываемая при удержании WASD (ед/с²).</summary>
    public const float MoveForce = 10.0f;

    /// <summary>Максимальная горизонтальная скорость мяча.</summary>
    public const float MaxHSpeed = 7.5f;

    /// <summary>Импульс пинка по Space.</summary>
    public const float KickPower = 8.0f;

    /// <summary>Коэффициент упругости отскока (0=глухой, 1=идеальный).</summary>
    public const float Bounciness = 0.6f;

    /// <summary>Затухание горизонтали на поверхности (per-second exponential decay).</summary>
    public const float GroundFriction = 0.9f;

    /// <summary>Затухание горизонтали в воздухе — почти нет.</summary>
    public const float AirDrag = 0.06f;

    /// <summary>Порог расстояния до стены, при котором мяч считается «у поверхности».</summary>
    public const float GroundThreshold = BallRadius * 0.75f;

    /// <summary>Включить подробные отладочные логи в консоль (horror FSM, spawn, shaders и т.д.).</summary>
    public const bool DebugLog = false;
}