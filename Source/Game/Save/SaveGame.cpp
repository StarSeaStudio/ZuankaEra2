#include "SaveGame.h"
#include "../Racer/Racer.h"
#include "Engine/Core/Collections/Dictionary.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Platform/File.h"
#include "Engine/Platform/FileSystem.h"
#include "Engine/Serialization/Json.h"
#include "Engine/Serialization/JsonWriters.h"

namespace
{
    struct CarSave
    {
        float Trained[(int32)PanelStat::MAX] = {};
        int32 Grade = -1; // -1 = 这台车没有升华技能
    };

    struct SaveData
    {
        Dictionary<String, int32> Values;
        Dictionary<String, CarSave> Cars;
    };

    String ReadKey(const rapidjson_flax::Value& name)
    {
        String key;
        key.SetUTF8(name.GetString(), (int32)name.GetStringLength());
        return key;
    }

    // 每次都从文件读，文件是唯一的真实数据 (手动删掉文件也马上生效)
    void Read(SaveData& data)
    {
        const String path = SaveGame::GetSavePath();
        if (!FileSystem::FileExists(path))
            return;
        Array<byte> bytes;
        if (File::ReadAllBytes(path, bytes) || bytes.IsEmpty())
            return;

        rapidjson_flax::Document doc;
        doc.Parse((const char*)bytes.Get(), (size_t)bytes.Count());
        if (doc.HasParseError() || !doc.IsObject())
            return;

        auto values = doc.FindMember("Values");
        if (values != doc.MemberEnd() && values->value.IsObject())
        {
            for (auto it = values->value.MemberBegin(); it != values->value.MemberEnd(); ++it)
            {
                if (it->value.IsInt())
                    data.Values[ReadKey(it->name)] = it->value.GetInt();
            }
        }

        auto cars = doc.FindMember("Cars");
        if (cars != doc.MemberEnd() && cars->value.IsObject())
        {
            for (auto it = cars->value.MemberBegin(); it != cars->value.MemberEnd(); ++it)
            {
                if (!it->value.IsObject())
                    continue;
                CarSave car;
                auto grade = it->value.FindMember("Grade");
                if (grade != it->value.MemberEnd() && grade->value.IsInt())
                    car.Grade = grade->value.GetInt();
                auto trained = it->value.FindMember("Trained");
                if (trained != it->value.MemberEnd() && trained->value.IsArray())
                {
                    const int32 count = Math::Min((int32)trained->value.Size(), (int32)PanelStat::MAX);
                    for (int32 i = 0; i < count; i++)
                    {
                        if (trained->value[i].IsNumber())
                            car.Trained[i] = trained->value[i].GetFloat();
                    }
                }
                data.Cars[ReadKey(it->name)] = car;
            }
        }
    }

    void Write(const SaveData& data)
    {
        rapidjson_flax::StringBuffer buffer;
        PrettyJsonWriter writer(buffer);
        writer.StartObject();

        writer.JKEY("Version");
        writer.Int(1);

        writer.JKEY("Values");
        writer.StartObject();
        for (const auto& e : data.Values)
        {
            writer.Key(e.Key);
            writer.Int(e.Value);
        }
        writer.EndObject();

        writer.JKEY("Cars");
        writer.StartObject();
        for (const auto& e : data.Cars)
        {
            writer.Key(e.Key);
            writer.StartObject();
            writer.JKEY("Grade");
            writer.Int(e.Value.Grade);
            writer.JKEY("Trained");
            writer.StartArray();
            for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
                writer.Float(e.Value.Trained[i]);
            writer.EndArray();
            writer.EndObject();
        }
        writer.EndObject();

        writer.EndObject();

        if (!FileSystem::DirectoryExists(Globals::ProductLocalFolder))
            FileSystem::CreateDirectory(Globals::ProductLocalFolder);
        File::WriteAllBytes(SaveGame::GetSavePath(), buffer.GetString(), (int32)buffer.GetSize());
    }
}

String SaveGame::GetSavePath()
{
    return Globals::ProductLocalFolder / TEXT("save.json");
}

bool SaveGame::LoadValue(const String& key, int32& value)
{
    SaveData data;
    Read(data);
    return data.Values.TryGet(key, value);
}

void SaveGame::SaveValue(const String& key, int32 value)
{
    SaveData data;
    Read(data);
    data.Values[key] = value;
    Write(data);
}

bool SaveGame::LoadCar(Racer* car)
{
    if (!car)
        return false;
    SaveData data;
    Read(data);
    CarSave save;
    if (!data.Cars.TryGet(car->GetSaveKey(), save))
        return false;
    for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        car->SetTrainedPoints((PanelStat)i, save.Trained[i]);
    if (save.Grade >= 0)
        car->SetSkillGrade(save.Grade);
    return true;
}

void SaveGame::SaveCar(Racer* car)
{
    if (!car)
        return;
    SaveData data;
    Read(data);
    CarSave save;
    for (int32 i = 0; i < (int32)PanelStat::MAX; i++)
        save.Trained[i] = car->GetTrainedPoints((PanelStat)i);
    save.Grade = car->GetSkillGrade();
    data.Cars[car->GetSaveKey()] = save;
    Write(data);
}

void SaveGame::DeleteSave()
{
    const String path = GetSavePath();
    if (FileSystem::FileExists(path))
        FileSystem::DeleteFile(path);
}
