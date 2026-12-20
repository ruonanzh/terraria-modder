using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Terraria;
using TerrariaModder.Core.Assets;

namespace TerrariaModder.Core.IO
{
    // Stage changed item records before vanilla writes the world. Recovery runs only
    // after a successful native load. It never writes, replaces or repairs a .wld.
    internal sealed class WorldSaveTransaction
    {
        private const int Format = 1;
        private readonly string _world;
        private readonly string _sidecar;
        private readonly string _journal;
        private readonly string _previousWorld;
        private readonly string _previousItems;
        private readonly string _next;

        private WorldSaveTransaction(string world, string previousWorld, string previousItems, string next)
        {
            _world = world;
            _sidecar = ModdataFile.GetWorldModdataPath(world);
            _journal = _sidecar + ".saving";
            _previousWorld = previousWorld;
            _previousItems = previousItems;
            _next = next;
        }

        internal static WorldSaveTransaction Begin(string world, List<ModdataFile.ItemEntry> items,
            List<ModdataFile.ItemEntry> preserved)
        {
            string path = ModdataFile.GetWorldModdataPath(world);
            if (Main.ActiveWorldFileData.IsCloudSave)
            {
                // Cloud persistence does not expose a local .wld for comparison.
                if (items.Count == 0 && preserved.Count == 0) ModdataFile.Delete(path);
                else if (!ModdataFile.Write(path, items, preserved))
                    throw new IOException("Could not save cloud world item records");
                return null;
            }

            Recover(world);
            if (Directory.Exists(path)) throw new IOException("World sidecar is a directory");
            if (!File.Exists(path) && items.Count == 0 && preserved.Count == 0) return null;

            // An empty versioned sidecar is a committed deletion. Removing the
            // primary alone would allow the legacy backup reader to revive old items.
            string next = ModdataFile.Serialize(items, preserved);
            if (File.Exists(path) && File.ReadAllText(path) == next) return null;

            var transaction = new WorldSaveTransaction(world, Digest(world), Digest(path), next);
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write(Format);
                writer.Write(Main.ActiveWorldFileData.UniqueId.ToByteArray());
                writer.Write(transaction._previousWorld);
                writer.Write(transaction._previousItems);
                writer.Write(next);
                writer.Flush();
                using (var sha = SHA256.Create())
                    writer.Write(sha.ComputeHash(buffer.GetBuffer(), 0, (int)buffer.Length));
                AtomicFile.WriteBytes(transaction._journal, buffer.ToArray());
            }
            return transaction;
        }

        internal static void Recover(string world)
        {
            if (Main.ActiveWorldFileData.IsCloudSave) return;
            string journal = ModdataFile.GetWorldModdataPath(world) + ".saving";
            if (!File.Exists(journal)) return;
            WorldSaveTransaction transaction;
            byte[] bytes = File.ReadAllBytes(journal);
            int length = bytes.Length - 32;
            using (var sha = SHA256.Create())
                if (length < 20 || !sha.ComputeHash(bytes, 0, length).SequenceEqual(bytes.Skip(length)))
                    throw new InvalidDataException("Damaged world save journal");
            using (var reader = new BinaryReader(new MemoryStream(bytes, 0, length, false)))
            {
                if (reader.ReadInt32() != Format || new Guid(reader.ReadBytes(16)) != Main.ActiveWorldFileData.UniqueId)
                    throw new InvalidDataException("World save journal belongs to a different world or version");
                transaction = new WorldSaveTransaction(world, reader.ReadString(), reader.ReadString(), reader.ReadString());
                if (reader.BaseStream.Position != reader.BaseStream.Length)
                    throw new InvalidDataException("Invalid world save journal");
            }
            transaction.Finish();
        }

        internal void Finish()
        {
            if (!File.Exists(_world)) throw new IOException("Missing native world for pending item save");
            if (Digest(_world) != _previousWorld)
            {
                // A previous process may have finished the replace but not the cleanup.
                if (!File.Exists(_sidecar) || File.ReadAllText(_sidecar) != _next)
                {
                    if (Digest(_sidecar) != _previousItems)
                        throw new IOException("World item records changed during save");
                    AtomicFile.WriteText(_sidecar, _next, Encoding.UTF8);
                }
            }
            File.Delete(_journal);
        }

        private static string Digest(string path)
        {
            if (!File.Exists(path)) return "";
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(input));
        }
    }
}
