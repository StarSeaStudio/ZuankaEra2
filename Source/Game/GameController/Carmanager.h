#pragma once

#include "Engine/Scripting/Script.h"
#include "Engine/Scripting/ScriptingObjectReference.h"
#include "Engine/Content/AssetReference.h"
#include "Engine/Level/Prefabs/Prefab.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Level/Actor.h"

/// <summary>
/// Chooses which car the player uses by spawning the car's prefab.
/// Put it on any actor (for example an empty "CarManager" actor), fill in CarPrefabs,
/// then call NextCar() from a button to cycle through the list.
/// </summary>
API_CLASS() class GAME_API CarManager : public Script
{
    API_AUTO_SERIALIZATION();
    DECLARE_SCRIPTING_TYPE(CarManager);

    /// <summary>Names of the cars, in the same order as CarPrefabs.</summary>
    API_FIELD() Array<String> CarNames;

    /// <summary>The car prefabs, in the same order as CarNames. Only prefabs in this list can be selected.</summary>
    API_FIELD() Array<AssetReference<Prefab>> CarPrefabs;

    /// <summary>Where the first car appears (optional). If empty, the car appears at this script's actor.</summary>
    API_FIELD() ScriptingObjectReference<Actor> SpawnPoint;

    /// <summary>Car used the first time the game starts.</summary>
    API_FIELD() int32 StartIndex = 0;

    /// <summary>Press C to switch car (handy for testing without a button).</summary>
    API_FIELD() bool EnableKeyboard = true;

    /// <summary>Switch to the next car (wraps back to the first one).</summary>
    API_FUNCTION() void NextCar();

    /// <summary>Switch to the previous car (wraps to the last one).</summary>
    API_FUNCTION() void PreviousCar();

    /// <summary>Switch to a specific car by its index in the list.</summary>
    API_FUNCTION() void SelectCar(int32 index);

    API_FUNCTION() int32 GetCurrentIndex() const { return _index; }
    API_FUNCTION() String GetCurrentCarName() const;

    /// <summary>The car that is in the scene right now (use it for your camera to follow).</summary>
    API_FUNCTION() Actor* GetCurrentCar() const { return _currentCar; }

    // [Script]
    void OnEnable() override;
    void OnUpdate() override;

private:
    int32 _index = 0;
    ScriptingObjectReference<Actor> _currentCar;

    // Remembered between scenes, so a car picked on the home page is still selected in the game scene.
    static int32 s_savedIndex;

    int32 CarCount() const;
    void Apply();
};