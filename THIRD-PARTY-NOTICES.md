# Third-party notices

Customize++ is a fork of [Customize+](https://github.com/Aether-Tools/CustomizePlus), whose code is licensed under
Apache-2.0; see [LICENSE.md](LICENSE.md). The parts listed below are licensed under GPL-3.0; see
[LICENSE-GPL-3.0.txt](LICENSE-GPL-3.0.txt). Because the plugin includes them, Customize++ as a whole is distributed
under GPL-3.0. The Apache-2.0 files keep their own licence.

# Bone map

The template editor's bone map adapts the bone map of Instant Pose and Instant Edit (same author, GPL-3.0), which
adapts [Brio](https://github.com/Etheirys/Brio) by Etheirys and contributors (GPL-3.0).

GPL-3.0 files in this repository:

- `CustomizePlusPlus/Resources/Pose/*.png`
- `CustomizePlusPlus/UI/Windows/BoneMap/BoneMapLayout.cs`
- `CustomizePlusPlus/UI/Windows/BoneMap/BoneMapView.cs`
- `CustomizePlusPlus/UI/Windows/MainWindow/Tabs/Templates/BoneEditorPanel.Map.cs`

From Brio revision `73e30cb11be94bb3ca72d062c8305a990f58756b`: the posing artwork
(`Brio/Resources/Embedded/Images/PoseBody.png`, `PoseArmor.png`, `PoseHand.png`, `PoseToes.png` and `PoseTail.png`),
which ships unmodified in `CustomizePlusPlus/Resources/Pose`; the bone positions on those pictures from
`Resources/Embedded/Data/GraphicalBonePosePositions.json`; and the mirrored layout from
`UI/Windows/Specialized/PosingGraphicalWindow.cs`.

From Brio revision `fd01093cae9f7145025d854c1bdd51a68c4d9f0f`: the head pictures
(`Brio/Resources/Embedded/Images/PoseHeadWithEars.png`, `PoseHeadMiqote.png`, `PoseHeadHroth.png` and
`PoseHeadVieraFloppy.png`), unmodified in `CustomizePlusPlus/Resources/Pose`, and their bone positions (`human_head`,
`miqote_head`, `hrothgar_head`, `viera_head_base` and the Viera ear variants) from that revision's
`GraphicalBonePosePositions.json`.

`PoseGroin.png` and the groin's bone positions come from Instant Edit. The layout code (`BoneMapLayout.cs`) comes from
Instant Pose's `Windows/PoseMap.cs`.
