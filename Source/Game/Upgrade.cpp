#include "Upgrade.h"
#include "AttributeCurve.h"
#include "Engine/Core/Random.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Level/Actor.h"
#include "Racer/Racer.h"
#include "Save/SaveGame.h"
Upgrade::Upgrade(const SpawnParams& params)
    : Script(params)
{
    // Enable ticking OnUpdate function
    _tickUpdate = true;
}

void Upgrade::OnEnable()
{
    // 存档里有就用存档的；第一次玩 (还没有存档) 就用编辑器里填的数
    SaveGame::LoadValue(TEXT("Money"), money);
    SaveGame::LoadValue(TEXT("Level"), level);
    SaveGame::LoadValue(TEXT("SodiumFiber_Omega"), SodiumFiber_Omega);
}

void Upgrade::SaveWallet()
{
    SaveGame::SaveValue(TEXT("Money"), money);
    SaveGame::SaveValue(TEXT("Level"), level);
    SaveGame::SaveValue(TEXT("SodiumFiber_Omega"), SodiumFiber_Omega);
}

int32 Upgrade::OnTrain()
{
    //计时1小时：随机1点属性+1
    //不要在意这些细节
    Racer* car = GetCar();
    if (!car)
        return -1;
    const int32 count = (int32)PanelStat::MAX;
    const int32 stat = Math::Min((int32)Random::RandRange(0.0f, (float)count), count - 1);
    car->AddBasePoints((PanelStat)stat, 1.0f);
    SaveGame::SaveCar(car);
    return stat;
}

Racer* Upgrade::GetCar()
{
    if (Car)
        return Car.Get();
    return GetActor() ? GetActor()->GetScript<Racer>() : nullptr;
}

bool Upgrade::OnUpgrade()
{
    if (SodiumFiber_Omega <= 0)
        return false;
    Racer* car = GetCar();
    if (!car)
        return false;
    // 满级 / 没有升华技能就不扣药剂
    if (!car->EnableSkill())
        return false;
    SodiumFiber_Omega--;
    SaveGame::SaveCar(car);
    SaveWallet();
    return true;
}

void Upgrade::OnReset()
{
}

void Upgrade::OnDisable()
{
    // Here you can add code that needs to be called when script is disabled (eg. unregister from events)
}

void Upgrade::OnUpdate()
{
    // Here you can add code that needs to be called every frame
}
