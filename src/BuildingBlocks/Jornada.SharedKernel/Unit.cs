namespace Jornada.SharedKernel;

/// <summary>The "no value" type for commands that return nothing: <c>ICommand&lt;Unit&gt;</c> and <c>Result&lt;Unit&gt;</c>.</summary>
public readonly record struct Unit
{
    /// <summary>The only value.</summary>
    public static Unit Value => default;
}
