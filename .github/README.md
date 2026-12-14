# bbbriosis

A personal fork of [Briosis](https://github.com/SHIGYL/Briosis).

Repository: https://github.com/twelvehouse/bbbriosis

## Changes from Briosis

- The **Timeline** window is a clip editor: one track per actor, with animation clips you drag, snap, box-select, and swap.
- Each clip can hold its own face, expression, Dynamic Face Control, and pose state. Clips blend into each other.
- A clip can play once and hold its last frame instead of looping.
- A keyframed free camera track runs alongside the actor tracks.
- Scenes save the timeline, with positions relative to the player, so a scene restores in another place.
- Bones can follow a bone of another actor, with an offset (from Brio-Anchor).
- **Lock Target** on the default camera keeps the camera still when an animation changes height.
- A set expression keeps blinking while it is held.
- Animation speed survives freeze, stop, and play. Each actor has a speed sync checkbox.
- `/briosis dev save` and `/briosis dev` save and restore a test scene.

## Install

Add this URL under Dalamud Settings, Experimental, Custom Plugin Repositories, then install bbbriosis:

```
https://raw.githubusercontent.com/twelvehouse/bbbriosis/main/.github/repo.json
```

It uses the same internal name as Briosis, so uninstall Briosis from other repositories first.
