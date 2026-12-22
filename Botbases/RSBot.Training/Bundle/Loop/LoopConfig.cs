namespace RSBot.Training.Bundle.Loop;

public class LoopConfig
{
    /// <summary>
    ///     Gets or sets the walk script.
    /// </summary>
    /// <value>
    ///     The walk script.
    /// </value>
    public string WalkScript { get; set; }

    /// <summary>
    ///     Gets a value indicating whether [use mount].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use mount]; otherwise, <c>false</c>.
    /// </value>
    public bool UseVehicle { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [use speed drug].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [use speed drug]; otherwise, <c>false</c>.
    /// </value>
    public bool UseReverse { get; set; }

    /// <summary>
    ///     Gets or sets the reverse return scroll destination mode (2 last return point,
    ///     3 last death point, 7 specified optional teleport).
    /// </summary>
    /// <value>
    ///     The reverse return scroll destination mode.
    /// </value>
    public byte ReverseScrollMode { get; set; } = 3;

    /// <summary>
    ///     Gets or sets the optional teleport ID used by reverse return scroll mode 7.
    /// </summary>
    /// <value>
    ///     The optional teleport ID.
    /// </value>
    public int ReverseScrollTeleportId { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether [cast buffs].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [cast buffs]; otherwise, <c>false</c>.
    /// </value>
    public bool CastBuffs { get; set; }
}
