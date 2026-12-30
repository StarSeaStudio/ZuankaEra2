using FlaxEngine;

namespace Game;

/// <summary>
/// 飞跃坡：车开进这个触发器后，暂时关掉贴地 (Racer.GroundHug)，让车按物理飞出去。
/// 用法：在坡顶前面放一个碰撞体 (Box Collider 之类)，勾上 Is Trigger，把这个脚本挂在碰撞体上。
/// 碰撞体要够大，车高速时一步物理会走几十厘米，太薄可能直接穿过去。
/// </summary>
public class JumpZone : Script
{
    [Tooltip("进入后多少秒不贴地。要够飞完整段，落地后贴地才会重新开始")]
    [Limit(0, 30)]
    public float Seconds = 3.0f;

    private Collider _collider;

    public override void OnEnable()
    {
        _collider = Actor as Collider;
        if (_collider == null)
        {
            Debug.LogWarning($"JumpZone ({Actor?.Name}) 要挂在勾了 Is Trigger 的碰撞体上");
            return;
        }
        if (!_collider.IsTrigger)
            Debug.LogWarning($"JumpZone ({Actor.Name}) 的碰撞体没勾 Is Trigger，车会撞上去");
        _collider.TriggerEnter += OnTriggerEnter;
    }

    public override void OnDisable()
    {
        if (_collider != null)
            _collider.TriggerEnter -= OnTriggerEnter;
        _collider = null;
    }

    private void OnTriggerEnter(PhysicsColliderActor other)
    {
        // 车身、车轮的碰撞体都挂在车 (刚体) 上，同一辆车会进来好几次，多次调用没关系
        var body = other?.AttachedRigidBody;
        var racer = body != null ? body.GetScript<Racer>() : null;
        racer?.SuppressGroundHug(Seconds);
    }
}
