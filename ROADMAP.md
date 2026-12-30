# ZuankaEraWinter — Version 1 checklist

Tick a box by changing `[ ]` to `[x]`.
Only Version 1 matters right now. Everything under "Later" waits until Version 1 is finished.

## Version 1

### Already working
- [x] Pure Racing mode (on by default)
- [x] Mecha-girl mode: one checkbox in Settings (the ACG quiz was removed). Friend build = delete that checkbox
- [x] Languages: Chinese / English / Spanish, switchable in Settings
- [x] Settings: language, volume, FPS
- [x] Steering gears (1 / 2 / 3 = 33% / 66% / 100%), switched on in Adjustment
- [x] Training: choose a stat, wait for it to finish, stat +1
      (named "Driver Training" in Pure Racing and "Sync Training" in ACG mode)

### Check these work
- [x] Chinese font: no more ▯ boxes anywhere
- [x] Steering gears: race with gears on and try 1 / 2 / 3
- [x] Training: set Train Seconds to 5 on UpgradeUI, train a stat, then restart the race and see that the stat went up
- [x] Training: Reset clears the training points (press it twice)
- [ ] Car choice: pick a car on MainPage with < >, start the race, and that car is the one you drive
- [ ] Car choice: the Upgrade page trains the car you picked (its name is at the top of the panel)

### Cars
- [ ] Default car: 3D model
- [ ] Default car: in the scene with only the Drive script (code in `Source/Game/DefaultCarController`), all stats around 50
- [ ] Default car: the player names it (12-character limit, a default name, test typing Chinese)
- [ ] Maple-Q: gentler drift / stability curves, so finishing a race isn't so hard

### Growth and progress
- [ ] Car record: mileage, races, wins (saved per car)
- [ ] Earning rewards from races (money / Sodium Fiber Ω), so training and upgrades have a source
- [ ] Skill choices at milestones (pick 1 of 2–3)

### ACG mode
- [ ] Storylet system: storylets stored in a JSON file, plus one C# picker
- [ ] 10–20 storylets in Chinese + English (Spanish players read English)
- [ ] Event lines during races (start / overtake / crash / drift / win)

### Clean-up
- [ ] Adjustment: replace the fake "Torque: 67" / "Current loss: 67%" with real numbers, or remove them
- [ ] Adjustment: steering sensitivity slider
- [ ] Settings button on MainPage

### Release
- [ ] Free demo on itch.io for the QQ group
- [ ] Fix what testers report

## Later (only after Version 1)
- More tracks, cars and storylets (to add a car: one line in `Source/Game/CarChoice/CarChoice.cs` + its name in the translation tables)
- XC-99's own skill (right now it is a plain Drive car you can pick)
- NBDOS: random skills and profiles built from hand-checked pieces
- Starter car's mecha-girl form in ACG mode (2–3 preset looks)
- Spanish translation of the story
- Phone support (every action needs a button)
- Steam (needs a parent: $100 per game + an adult's account)
