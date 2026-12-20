# Local world save regression tests

Run `dotnet run --project tests/WorldSaves` with the .NET 8 runtime and an
SDK that can target .NET 8. The tests use temporary files and the production
save classes. Small Terraria and Harmony doubles record and exercise the
registered callbacks. No game files or actual player saves are needed.

## What recovery covers

Terraria signals world unload before its final save. Keep inactive records
and pending items until the next load. The in-memory owner must match the
world being saved. A different world starts with an empty pending list.
If no slot is free, the item remains in `pending_world` until claimed.

For local worlds, Core stages a changed sidecar in `<world>.wld.moddata.saving`.
It includes the world ID, previous world and sidecar digests, the proposed
item records and a checksum. When the native write finishes or the world
next loads successfully, Core compares the native world with the previous
digest. An unchanged world keeps the old records. A changed world receives
the staged records unless the sidecar has independently changed.
The last withdrawal commits an empty record set so a stale backup cannot
recreate a claimed item.

If recovery reports a mismatch, keep the journal, world, sidecar and backups.
Inspect them together before saving again. Recovery assumes that only this
client writes the world between interruption and recovery. Reopen with the
same mod set before making other changes. Recovery cannot repair a corrupt
native world or guarantee a single transaction across the player and world
files. Cloud worlds retain their separate upstream save path.

Keep independent backups. In one forced exit after the native world write,
the world and staged item records recovered, but the rolling vanilla backup
was only a prefix of the previous world. A backup filename does not establish
that its contents are complete.

## Client checks

Use only disposable worlds A and B. Start with one custom item in A's chest,
another in the character inventory, and a second mod that registers an item.

1. Disable the first mod. Save A, load and save B, then load A again in the
   same process. Re-enable the first mod. Verify one chest item in A, none
   in B and one inventory item on the character.
2. With the first mod disabled, fill every slot of A's chest. Re-enable the
   mod. Expect one pending item in A, none in B and one when returning to A.
   Repeat after disabling the mod and saving. Withdraw twice. Reopen and
   check that the character received only one additional item.
3. Move the item to another chest slot. Interrupt the test process before
   saving, after staging but before the native write, and after the native
   write but before sidecar publication. Start each trial from an independent
   copy. Compare file digests and verify the expected slot after restarting.
   Never interrupt a real player session.
