using UnityEngine;
using Mirror;
using HR.Map;

namespace HR.Object.Skill{
// Usada Pekora's bazooka rocket: fired in a straight line and moved
// entirely server-side (plain transform translation, no Rigidbody/physics
// and no player steering once launched - unlike OllieHeadBomb, which stays
// player-piloted the whole flight). Stops the instant the very next cell
// ahead is a wall/destructible/pushable(including Lamy's Yukimin, which is
// just CellType.Pushable)/another bomb (GridManager.IsOccupied), a Bush
// (IsOccupied deliberately excludes Bush so it doesn't block ordinary
// movement/placement - checked explicitly here instead, per spec: grass
// stops it too), or a character standing there (GridManager.IsPlayerAt,
// which IsOccupied doesn't cover at all - nothing about a standing player
// is a registered grid occupant). Stop decisions are pure grid-cell lookups
// rather than collider/trigger overlap - same reasoning as Kanade's dropped
// sign item (a flying object's own trigger firing the instant it spawns
// overlapping something is a real risk, grid lookups don't have that
// problem). Once stopped, this becomes a normal bomb sitting in that cell -
// it just didn't start counting its fuse down until now (see StopAndArm) -
// everything after that (explosion, cross-blast, chain reaction, block
// destruction) is 100% inherited, unmodified BombBase.
public class PekoraRocket : BombBase
{
    [SerializeField] float rocketLength = 0.75f;
    [SerializeField] float rocketRadius = 0.32f;
    [SerializeField] Color rocketColor = new Color(0.9f, 0.9f, 0.85f);
    [Tooltip("How far above the floor this rides while actually flying - purely visual (GridManager.WorldToGrid ignores Y entirely), reset back to 0 the instant it lands (see StopAndArm) so it settles at the same height a normal placed bomb sits at.")]
    [SerializeField] float flightHeight = 0.4f;

    Vector2Int facingDir;
    float moveSpeed;
    bool hasStopped;

    void Awake()
    {
        ProceduralShapes.BuildRocket(transform, rocketLength, rocketRadius, rocketColor);
    }

    // Set right after Instantiate, before NetworkServer.Spawn - same timing
    // as the inherited SetOwner/SetPower/SetFuseTime (see
    // PekoraSkill.Activate()).
    public void Configure(Vector2Int direction, float speed)
    {
        facingDir = direction;
        moveSpeed = speed;
    }

    public override void OnStartServer()
    {
        // bombCollider itself is private to BombBase (not protected) - same
        // workaround OllieHeadBomb uses, relying on this prefab having only
        // the one Collider, the same one bombCollider is wired to in the
        // Inspector.
        GetComponent<Collider>().isTrigger = true;
        suppressOccupantTracking = true;
        transform.position += Vector3.up * flightHeight;
        // Deliberately skips BombBase's own immediate GridCell registration
        // (AddComponent<GridCell>() at the spawn cell) - same reasoning as
        // OllieHeadBomb.OnStartServer: this doesn't occupy a fixed cell
        // until it's actually done flying (see StopAndArm).
    }

    // Deliberately doesn't call base.Start() - a normal bomb starts
    // counting its fuse down the instant it's placed, but this one only
    // starts once it's actually landed (see StopAndArm).
    protected override void Start()
    {
    }

    [ServerCallback]
    void Update()
    {
        if (hasStopped) return;

        Vector2Int currentCoord = GridManager.Instance.WorldToGrid(transform.position);
        Vector2Int nextCoord = currentCoord + facingDir;
        if (ShouldStopAt(nextCoord))
        {
            StopAndArm(currentCoord);
            return;
        }

        transform.position += new Vector3(facingDir.x, 0f, facingDir.y) * moveSpeed * Time.deltaTime;
    }

    bool ShouldStopAt(Vector2Int coord)
    {
        if (GridManager.Instance.IsOccupied(coord)) return true;
        if (GridManager.Instance.IsPlayerAt(coord)) return true;
        if (GridManager.Instance.TryGetCell(coord, out GridCell cell) && cell.type == CellType.Bush) return true;
        return false;
    }

    void StopAndArm(Vector2Int coord)
    {
        hasStopped = true;
        // Snap to the exact cell center it stopped at - continuous
        // per-frame movement would otherwise leave it sitting wherever it
        // happened to be mid-step when the lookahead tripped.
        transform.position = GridManager.Instance.GridToWorld(coord);
        suppressOccupantTracking = false;
        gridCell = gameObject.AddComponent<GridCell>();
        gridCell.type = CellType.Bomb;
        Invoke(nameof(SpawnExplosion), BombTime);
    }
}
}
