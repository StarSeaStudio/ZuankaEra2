#include "CarManager.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Math.h"
#include "Engine/Input/Input.h"
#include "Engine/Level/Prefabs/PrefabManager.h"
 
int32 CarManager::s_savedIndex = -1;
 
CarManager::CarManager(const SpawnParams& params)
    : Script(params)
{
    // Enable ticking OnUpdate function
    _tickUpdate = true;
 
    // Default names, you can change them in the editor
    CarNames.Add(TEXT("Maple-Q"));
    CarNames.Add(TEXT("Default-car"));
    // CarNames.Add(TEXT("XC-99"));
    // CarNames.Add(TEXT("DL-01"));
    // CarNames.Add(TEXT("ZD-37"));
}
 
int32 CarManager::CarCount() const
{
    // Only cars that have a prefab can be chosen
    return CarPrefabs.Count();
}
 
void CarManager::OnEnable()
{
    const int32 count = CarCount();
    if (count <= 0)
    {
        LOG(Warning, "CarManager: no car prefabs in the list");
        return;
    }
 
    // Use the car chosen earlier (e.g. on the home page), otherwise the start car
    const int32 wanted = s_savedIndex >= 0 ? s_savedIndex : StartIndex;
    _index = Math::Clamp(wanted, 0, count - 1);
    Apply();
}
 
void CarManager::OnUpdate()
{
    if (EnableKeyboard && Input::GetKeyDown(KeyboardKeys::C))
    {
        NextCar();
    }
}
 
void CarManager::NextCar()
{
    const int32 count = CarCount();
    if (count <= 0)
        return;
 
    // Same idea as: if (cnt > 4) cnt = 0; else cnt++
    _index = (_index + 1) % count;
    Apply();
}
 
void CarManager::PreviousCar()
{
    const int32 count = CarCount();
    if (count <= 0)
        return;
 
    _index = (_index - 1 + count) % count;
    Apply();
}
 
void CarManager::SelectCar(int32 index)
{
    const int32 count = CarCount();
    if (count <= 0)
        return;
 
    _index = Math::Clamp(index, 0, count - 1);
    Apply();
}
 
String CarManager::GetCurrentCarName() const
{
    if (_index >= 0 && _index < CarNames.Count())
        return CarNames[_index];
    return String::Format(TEXT("Car {0}"), _index + 1);
}
 
void CarManager::Apply()
{
    Prefab* prefab = CarPrefabs[_index].Get();
    if (!prefab)
    {
        LOG(Warning, "CarManager: prefab {0} is empty", _index);
        return;
    }
 
    s_savedIndex = _index;
 
    // Where the new car appears: where the old car was, otherwise the spawn point, otherwise this actor
    Vector3 position = Vector3::Zero;
    Quaternion rotation = Quaternion::Identity;
    if (_currentCar)
    {
        position = _currentCar->GetPosition();
        rotation = _currentCar->GetOrientation();
 
        // Deleting happens at the end of the frame: move the old car far away first so the two cars never overlap.
        // Don't SetIsActive(false) here: an inactive WheeledVehicle crashes Flax 1.12's vehicle physics
        // (ScenePhysX::UpdateVehicles reads the wrong vehicle when an inactive one comes before an active one)
        _currentCar->SetPosition(position + Vector3(0.0f, -1000000.0f, 0.0f));
        _currentCar->DeleteObject();
    }
    else if (SpawnPoint)
    {
        position = SpawnPoint->GetPosition();
        rotation = SpawnPoint->GetOrientation();
    }
    else if (GetActor())
    {
        position = GetActor()->GetPosition();
        rotation = GetActor()->GetOrientation();
    }
 
    _currentCar = PrefabManager::SpawnPrefab(prefab, position, rotation);
    if (!_currentCar)
    {
        LOG(Warning, "CarManager: failed to spawn car {0}", GetCurrentCarName());
        return;
    }
 
    LOG(Info, "Car selected: {0} ({1})", GetCurrentCarName(), _index);
}
 