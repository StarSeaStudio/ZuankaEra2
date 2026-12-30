#pragma once

#include "Engine/Scripting/ScriptingType.h"
#include "Engine/Core/Types/String.h"

class Racer;

// 存档：保存在 <用户 AppData>/<公司>/<产品>/save.json，跟场景和 Play 模式无关
// 保存的内容：
//   数值 (金钱、药剂等，按名字保存)
//   每台车训练加的分数 + 升华等级 (按车的 SaveKey 保存，只存 "加了多少"，不存场景里写的分数)
API_CLASS(Static) class GAME_API SaveGame
{
DECLARE_SCRIPTING_TYPE_MINIMAL(SaveGame);

public:
    // 存档文件的完整路径
    API_FUNCTION() static String GetSavePath();

    // 按名字读一个数值。存档里没有就返回 false，value 不变
    API_FUNCTION() static bool LoadValue(const String& key, API_PARAM(Ref) int32& value);
    // 按名字存一个数值 (立刻写入文件)
    API_FUNCTION() static void SaveValue(const String& key, int32 value);

    // 把存档里这台车的训练分数和升华等级读到车上。存档里没有这台车就返回 false
    API_FUNCTION() static bool LoadCar(Racer* car);
    // 把这台车现在的训练分数和升华等级写进存档 (立刻写入文件)
    API_FUNCTION() static void SaveCar(Racer* car);

    // 删除整个存档 (测试用)
    API_FUNCTION() static void DeleteSave();
};
