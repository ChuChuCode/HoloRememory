namespace HR.Map{
// Implemented by anything BushBlock/SmokeField can conceal while it's
// standing/sitting inside one. Each implementer decides for itself what
// "hidden" actually looks like on its own renderers - a character or bomb
// (see IBushTeamOwned below) still shows its owner's own team a silhouette,
// while a plain Item/PushableBlock has no owner to show one to, so it just
// disables its renderers outright for everyone (see Item.SetHiddenInBush).
public interface IBushHideable
{
    void SetHiddenInBush(bool hidden);
}

// Optional second interface for whichever IBushHideable types actually have
// a team - lets BushBlock's own occupantTeamIds (which drives the BUSH's
// own material swap, letting your team see your ally's silhouette through
// it) include bombs alongside characters, without also reacting to a
// teamless crate/Yukimin hiding inside it (nobody should get to see through
// a bush just because an unowned crate happens to be sitting under it).
public interface IBushTeamOwned
{
    int BushTeamID { get; }
}
}
