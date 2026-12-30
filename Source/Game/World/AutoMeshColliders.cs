using System;
using FlaxEngine;

namespace Game;

/// <summary>
/// 一个模型对应的碰撞数据。
/// </summary>
[Serializable]
public struct ModelCollisionPair
{
    [Tooltip("要加碰撞的模型，比如 Road")]
    public Model Model;

    [Tooltip("这个模型的碰撞数据 (在内容窗口右键模型 → Create collision data 生成)")]
    public CollisionData Collision;
}

/// <summary>
/// 游戏开始时，给这个 Actor 下面所有用到指定模型的 StaticModel 自动加上 MeshCollider。
/// 挂在场景根节点上就能覆盖整个场景；以后新摆的路也会自动有碰撞，不用一个个手动加。
/// 已经有 MeshCollider 子物体的不会重复添加。
/// </summary>
public class AutoMeshColliders : Script
{
    [Tooltip("模型 → 碰撞数据 的对应表")]
    public ModelCollisionPair[] Pairs = Array.Empty<ModelCollisionPair>();

    /// <inheritdoc />
    public override void OnStart()
    {
        if (Pairs == null || Pairs.Length == 0)
        {
            Debug.LogWarning("AutoMeshColliders: 没有设置任何 模型 → 碰撞数据，什么都没做");
            return;
        }

        int added = 0;
        AddRecursive(Actor, ref added);
        Debug.Log($"AutoMeshColliders: 加了 {added} 个碰撞体");
    }

    private void AddRecursive(Actor actor, ref int added)
    {
        if (actor is StaticModel staticModel)
            TryAdd(staticModel, ref added);

        // 先拷一份，避免添加碰撞体子物体时改到正在遍历的列表
        var children = actor.Children;
        foreach (var child in children)
        {
            if (child is MeshCollider)
                continue;
            AddRecursive(child, ref added);
        }
    }

    private void TryAdd(StaticModel staticModel, ref int added)
    {
        var model = staticModel.Model;
        if (model == null)
            return;

        CollisionData collision = null;
        foreach (var pair in Pairs)
        {
            if (pair.Model == model)
            {
                collision = pair.Collision;
                break;
            }
        }
        if (collision == null)
            return;

        if (staticModel.GetChild<MeshCollider>() != null)
            return;

        var collider = new MeshCollider
        {
            Name = "AutoCollider",
            CollisionData = collision,
        };
        Level.SpawnActor(collider, staticModel);
        collider.LocalTransform = Transform.Identity;
        added++;
    }
}
