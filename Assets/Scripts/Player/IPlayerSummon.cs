namespace HR.Object.Skill{
// Empty on purpose - a pure tag for "a character's skill summoned this
// object" (SSRB today, any future character's similar summon later),
// checked via GetComponent<IPlayerSummon>() != null wherever something
// needs to treat these specially without enumerating every concrete type
// (e.g. "is this a player summon" for Noel's hammer/bomb-blast handling,
// if that's ever needed - nothing checks this yet). Separate from
// IHomingSummon - not every player summon chases a target, and not every
// future need for "is this a player summon" cares whether it does.
public interface IPlayerSummon
{
}
}
