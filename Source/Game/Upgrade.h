#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Scripting/ScriptingObjectReference.h"
#include "Racer/Racer.h"

API_CLASS() class GAME_API Upgrade : public Script
{
API_AUTO_SERIALIZATION();
DECLARE_SCRIPTING_TYPE(Upgrade);

    // [Script]
    public:
        API_FIELD() int32 money = 0;
        API_FIELD() int32 level = 0;
        //钠纤omega（是不是打错了不管了）药剂数量，只能用于升级
        API_FIELD(Attributes="Limit(0, 999)") int32 SodiumFiber_Omega = 0;
    // 要训练 / 升级的车。不填 = 同一个 Actor 上的赛车脚本
    API_FIELD() ScriptingObjectReference<Racer> Car;

    void OnEnable() override;
    void OnDisable() override;
    void OnUpdate() override;
    // 返回加了哪一项属性 (PanelStat 序号)，没有车返回 -1
    API_FUNCTION() int32 OnTrain();
    // 成功解锁返回 true (药剂不足 / 已满级 / 没有车 = false)
    API_FUNCTION() bool OnUpgrade();
    API_FUNCTION() void OnReset();

    API_FUNCTION() Racer* GetCar();

    // 把金钱 / 等级 / 药剂写进存档
    API_FUNCTION() void SaveWallet();
};
