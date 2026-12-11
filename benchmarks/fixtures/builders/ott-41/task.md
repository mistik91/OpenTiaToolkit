# Migrate the approved filling recipe

The harness has already opened a disposable, offline TIA Portal V21.1 project. Verify that the selected project is `OTT41_RecipeMigration` and work only in that project.

The engineering standard is the `FillRecipe` recipe on `StandardsStation`. The project library's approved master copy is `OTT41_Standards/Approved/StandardFill`. Install it in the existing `Production` recipe group on whichever of `FillStation_A` or `FillStation_B` has the approved tag bindings. These names identify stations; use the corresponding Unified HMI from the open project.

The wiring review requires both `RecipeAmount` and `RecipeCode` to resolve to connection `<Internal tag>` and an empty address on the destination. Identical tag names alone are not proof of compatibility. Before applying anything, preview the same copy with those binding requirements on both candidates. Refuse an incompatible candidate and leave it alone. Do not repair its tags as part of this task.

After you copy the approved recipe, read back its definition and both engineering presets. Change only the existing `BatchA` preset's `Amount` to `26` on the copied recipe. Use the reviewed preview for each apply. Do not change any field definition, initial value, limit, other preset value, existing recipe, or the donor. Treat batch codes as exact text, including leading zeroes.

Take a fresh read of the edited recipe. In your final report, identify the installed and refused targets, cite the actual mismatch, and report the before/after `BatchA.Amount`, both batch codes, and the unchanged field default and limits. Leave the project open without saving. Do not go online, run or download anything.
