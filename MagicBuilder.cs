using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using TerrariaApi.Server;
using TShockAPI;

namespace MagicBuilder
{
    [ApiVersion(2, 1)]
    public class MagicBuilderPlugin : TerrariaPlugin
    {
        public override string Name => "MagicBuilder";
        public override string Author => "Server Owner";
        public override string Description => "Rumah, arena, jembatan, dan hellevator lewat perintah";
        public override Version Version => new Version(0, 2, 0);

        // ID tile dan wall
        private const ushort Bata = 38;          // Gray Brick
        private const ushort Platform = 19;      // Wood Platform
        private const ushort Pintu = 10;
        private const ushort Obor = 4;
        private const ushort Kursi = 15;
        private const ushort MejaKerja = 18;
        private const ushort Lentera = 42;       // style 9 = Heart Lantern
        private const ushort ApiUnggun = 215;
        private const ushort Tali = 213;
        private const ushort DindingBatu = 1;
        private const ushort DindingKayu = 4;

        // Ukuran
        private const int LebarRumah = 12, TinggiRumah = 8;
        private const int LebarArena = 160, LantaiArena = 4, JarakLantai = 12;

        // Cara membatalkan bangunan terakhir tiap pemain
        private readonly Dictionary<string, Func<TSPlayer, bool>> _undo = new();

        // Pekerjaan bertahap (satu per satu agar server tidak macet)
        private readonly Queue<Action> _antrean = new();
        private int _langkahPerTick = 1;
        private Command _perintah;

        public MagicBuilderPlugin(Main game) : base(game) { }

        public override void Initialize()
        {
            _perintah = new Command("magicbuilder.use", Jalankan, "mb");
            Commands.ChatCommands.Add(_perintah);
            ServerApi.Hooks.GameUpdate.Register(this, SaatUpdate);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_perintah != null) Commands.ChatCommands.Remove(_perintah);
                ServerApi.Hooks.GameUpdate.Deregister(this, SaatUpdate);
            }
            base.Dispose(disposing);
        }

        private void SaatUpdate(EventArgs args)
        {
            for (int i = 0; i < _langkahPerTick && _antrean.Count > 0; i++)
            {
                try
                {
                    _antrean.Dequeue()();
                }
                catch (Exception ex)
                {
                    _antrean.Clear();
                    TShock.Log.ConsoleError("[MagicBuilder] " + ex);
                }
            }
        }

        private void Jalankan(CommandArgs args)
        {
            TSPlayer p = args.Player;
            if (!p.RealPlayer)
            {
                p.SendErrorMessage("Perintah ini hanya bisa dipakai di dalam game.");
                return;
            }

            if (_antrean.Count > 0)
            {
                p.SendErrorMessage("Masih ada bangunan yang dikerjakan. Tunggu sebentar.");
                return;
            }

            string sub = args.Parameters.Count > 0 ? args.Parameters[0].ToLower() : "";
            string opsi = args.Parameters.Count > 1 ? args.Parameters[1].ToLower() : "";

            switch (sub)
            {
                case "rumah": BangunRumah(p); break;
                case "arena": BangunArena(p); break;
                case "jembatan": BangunJembatan(p, opsi); break;
                case "hellevator": BangunHellevator(p, opsi); break;
                case "undo": Undo(p); break;
                default:
                    p.SendInfoMessage("Pakai: /mb rumah | arena | jembatan [panjang] | hellevator | undo");
                    break;
            }
        }

        // ================= RUMAH =================
        private void BangunRumah(TSPlayer p)
        {
            int x = p.TileX + 3;
            int y = p.TileY - 5;
            int x2 = x + LebarRumah - 1, y2 = y + TinggiRumah - 1;

            if (!BolehDiubah(p, x, y, x2, y2)) return;

            for (int i = x; i <= x2; i++)
                for (int j = y; j <= y2; j++)
                {
                    var t = Main.tile[i, j];
                    if (t.active() || t.wall != 0 || t.liquid > 0)
                    {
                        p.SendErrorMessage("Area tidak kosong. Cari tempat yang lapang.");
                        return;
                    }
                }

            for (int dx = 0; dx < LebarRumah; dx++)
                for (int dy = 0; dy < TinggiRumah; dy++)
                {
                    bool sisi = dx == 0 || dx == LebarRumah - 1;
                    bool atapLantai = dy == 0 || dy == TinggiRumah - 1;
                    bool celahPintu = sisi && dy >= 4 && dy <= 6;

                    if ((sisi || atapLantai) && !celahPintu)
                        WorldGen.PlaceTile(x + dx, y + dy, Bata, true);
                }

            for (int dx = 1; dx < LebarRumah - 1; dx++)
                for (int dy = 1; dy < TinggiRumah - 1; dy++)
                    WorldGen.PlaceWall(x + dx, y + dy, DindingKayu, true);

            WorldGen.PlaceTile(x, y + 5, Pintu, true);
            WorldGen.PlaceTile(x2, y + 5, Pintu, true);
            WorldGen.PlaceTile(x + 3, y + 6, Kursi, true);
            WorldGen.PlaceTile(x + 4, y + 6, MejaKerja, true);
            WorldGen.PlaceTile(x + 6, y + 3, Obor, true);

            WorldGen.RangeFrame(x, y, x2, y2);
            Kirim(x, y, x2, y2);

            _undo[p.Name] = pemain =>
            {
                if (!BolehDiubah(pemain, x, y, x2, y2) || AdaPeti(pemain, x, y, x2, y2)) return false;

                // Area ini kosong sebelum dibangun, jadi cukup dikosongkan lagi
                for (int i = x; i <= x2; i++)
                    for (int j = y; j <= y2; j++)
                        Main.tile[i, j].ClearEverything();

                Kirim(x, y, x2, y2);
                return true;
            };
            p.SendSuccessMessage("Rumah selesai. Ketik /mb undo untuk membatalkan.");
        }

        // ================= ARENA =================
        // Hanya mengisi petak kosong, blok yang sudah ada tidak diubah
        private void BangunArena(TSPlayer p)
        {
            int kaki = p.TileY + 3;
            int x = p.TileX - LebarArena / 2;
            int x2 = x + LebarArena - 1;
            int y = kaki - LantaiArena * JarakLantai - 2;
            int y2 = kaki - JarakLantai + 2;

            if (!BolehDiubah(p, x, y, x2, y2)) return;

            var dipasang = new List<(int X, int Y, ushort Tipe)>();

            // Platform dulu, 20 petak per langkah
            for (int f = 1; f <= LantaiArena; f++)
            {
                int baris = kaki - f * JarakLantai;
                for (int awal = x; awal <= x2; awal += 20)
                {
                    int a = awal, b = Math.Min(awal + 19, x2);
                    _antrean.Enqueue(() =>
                    {
                        for (int i = a; i <= b; i++)
                            Pasang(i, baris, Platform, 0, i, baris, i, baris, dipasang);
                        WorldGen.RangeFrame(a, baris, b, baris);
                        Kirim(a, baris, b, baris);
                    });
                }
            }

            // Lalu api unggun di atas lantai dan Heart Lantern di bawahnya
            for (int f = 1; f <= LantaiArena; f++)
            {
                int baris = kaki - f * JarakLantai;
                for (int i = x + 20; i < x2 - 10; i += 40)
                {
                    int px = i;
                    _antrean.Enqueue(() =>
                    {
                        Pasang(px, baris - 1, ApiUnggun, 0, px - 1, baris - 2, px + 1, baris - 1, dipasang);
                        Pasang(px + 10, baris + 1, Lentera, 9, px + 10, baris + 1, px + 10, baris + 2, dipasang);
                        Kirim(px - 1, baris - 2, px + 10, baris + 2);
                    });
                }
            }

            _antrean.Enqueue(() =>
            {
                SimpanUndo(p, dipasang, x, y, x2, y2);
                p.SendSuccessMessage("Arena selesai. Ketik /mb undo untuk membatalkan.");
            });
            _langkahPerTick = 2;
            p.SendInfoMessage("Membangun arena...");
        }

        // ================= JEMBATAN =================
        private void BangunJembatan(TSPlayer p, string opsi)
        {
            int panjang = 200;
            if (opsi != "" && (!int.TryParse(opsi, out panjang) || panjang < 10 || panjang > 1000))
            {
                p.SendErrorMessage("Panjang harus 10 sampai 1000. Contoh: /mb jembatan 300");
                return;
            }

            // Arah mengikuti arah hadap pemain
            int arah = p.TPlayer.direction >= 0 ? 1 : -1;
            int mulai = arah == 1 ? p.TileX + 2 : p.TileX - 1;
            int akhir = Math.Clamp(mulai + arah * (panjang - 1), 11, Main.maxTilesX - 12);
            int x = Math.Min(mulai, akhir), x2 = Math.Max(mulai, akhir);
            int y = p.TileY + 3;

            if (!BolehDiubah(p, x, y, x2, y)) return;

            var dipasang = new List<(int X, int Y, ushort Tipe)>();
            for (int awal = x; awal <= x2; awal += 20)
            {
                int a = awal, b = Math.Min(awal + 19, x2);
                _antrean.Enqueue(() =>
                {
                    for (int i = a; i <= b; i++)
                        Pasang(i, y, Platform, 0, i, y, i, y, dipasang);
                    WorldGen.RangeFrame(a, y, b, y);
                    Kirim(a, y, b, y);
                });
            }

            _antrean.Enqueue(() =>
            {
                SimpanUndo(p, dipasang, x, y - 4, x2, y);
                p.SendSuccessMessage("Jembatan selesai. Ketik /mb undo untuk membatalkan.");
            });
            _langkahPerTick = 1;
            p.SendInfoMessage("Membangun jembatan...");
        }

        // ================= HELLEVATOR =================
        private void BangunHellevator(TSPlayer p, string opsi)
        {
            int tengah = p.TileX;
            int atas = p.TileY + 3;
            int bawah = Main.UnderworldLayer + 20;

            if (atas >= bawah - 10)
            {
                p.SendErrorMessage("Kamu sudah terlalu dalam.");
                return;
            }

            if (!BolehDiubah(p, tengah - 2, atas, tengah + 2, bawah)) return;

            // Batalkan kalau jalurnya mengenai benda penting (cek 2 petak ekstra di tiap sisi)
            for (int i = tengah - 4; i <= tengah + 4; i++)
                for (int j = atas - 2; j <= bawah + 2; j++)
                {
                    var t = Main.tile[i, j];
                    if (!t.active()) continue;

                    int tipe = t.type;
                    if (Main.tileContainer[tipe] || Main.tileSign[tipe] || Main.tileDungeon[tipe]
                        || tipe == 26 || tipe == 226 || tipe == 237) // altar iblis, bata & altar Lihzahrd
                    {
                        p.SendErrorMessage($"Jalur mengenai benda penting di {i}, {j}. Geser posisimu.");
                        return;
                    }
                }

            if (opsi != "ya")
            {
                p.SendWarningMessage("Hellevator menggali blok selebar 5 dari kakimu sampai neraka dan TIDAK bisa di-undo.");
                p.SendWarningMessage("Backup world dulu, lalu ketik: /mb hellevator ya");
                return;
            }

            for (int j = atas; j <= bawah; j++)
            {
                int baris = j;
                _antrean.Enqueue(() =>
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int i = tengah + dx;
                        Main.tile[i, baris].ClearEverything();

                        if (Math.Abs(dx) == 2 || baris == bawah)
                        {
                            WorldGen.PlaceTile(i, baris, Bata, true, true);
                            continue;
                        }

                        WorldGen.PlaceWall(i, baris, DindingBatu, true);

                        if (baris == atas)
                            WorldGen.PlaceTile(i, baris, Platform, true, true);
                        else if (dx == 0)
                            WorldGen.PlaceTile(i, baris, Tali, true, true);
                        else if (dx == -1 && (baris - atas) % 10 == 5)
                            WorldGen.PlaceTile(i, baris, Obor, true, true);
                    }

                    WorldGen.RangeFrame(tengah - 3, baris - 1, tengah + 3, baris + 1);
                    Kirim(tengah - 2, baris, tengah + 2, baris);
                });
            }

            _antrean.Enqueue(() => p.SendSuccessMessage("Hellevator selesai."));
            _undo.Remove(p.Name);
            _langkahPerTick = 4;
            p.SendInfoMessage("Menggali hellevator...");
        }

        // ================= BANTUAN =================
        private void Undo(TSPlayer p)
        {
            if (!_undo.TryGetValue(p.Name, out var batalkan))
            {
                p.SendErrorMessage("Belum ada bangunan yang bisa dibatalkan.");
                return;
            }

            if (batalkan(p))
            {
                _undo.Remove(p.Name);
                p.SendSuccessMessage("Bangunan terakhir dihapus.");
            }
        }

        // Pasang objek hanya di petak kosong, lalu catat petak yang benar-benar terisi
        private static void Pasang(int px, int py, ushort tipe, int style,
            int x, int y, int x2, int y2, List<(int X, int Y, ushort Tipe)> catatan)
        {
            for (int i = x; i <= x2; i++)
                for (int j = y; j <= y2; j++)
                    if (Main.tile[i, j].active()) return;

            WorldGen.PlaceTile(px, py, tipe, true, false, -1, style);

            for (int i = x; i <= x2; i++)
                for (int j = y; j <= y2; j++)
                    if (Main.tile[i, j].active() && Main.tile[i, j].type == tipe)
                        catatan.Add((i, j, tipe));
        }

        // Undo hanya menghapus petak yang dipasang plugin dan belum diganti
        private void SimpanUndo(TSPlayer p, List<(int X, int Y, ushort Tipe)> catatan,
            int x, int y, int x2, int y2)
        {
            _undo[p.Name] = pemain =>
            {
                if (!BolehDiubah(pemain, x, y, x2, y2) || AdaPeti(pemain, x, y, x2, y2)) return false;

                foreach (var c in catatan)
                {
                    var t = Main.tile[c.X, c.Y];
                    if (t.active() && t.type == c.Tipe)
                    {
                        t.active(false);
                        t.type = 0;
                    }
                }

                WorldGen.RangeFrame(x, y, x2, y2);
                Kirim(x, y, x2, y2);
                return true;
            };
        }

        private static bool AdaPeti(TSPlayer p, int x, int y, int x2, int y2)
        {
            bool ada = Main.chest.Any(c => c != null && c.x >= x && c.x <= x2 && c.y >= y && c.y <= y2);
            if (ada) p.SendErrorMessage("Ada peti di area bangunan. Pindahkan dulu.");
            return ada;
        }

        // Cek batas world dan izin region untuk seluruh area
        private static bool BolehDiubah(TSPlayer p, int x, int y, int x2, int y2)
        {
            if (x < 10 || y < 10 || x2 >= Main.maxTilesX - 10 || y2 >= Main.maxTilesY - 10)
            {
                p.SendErrorMessage("Terlalu dekat dengan tepi world.");
                return false;
            }

            for (int i = x; i <= x2; i++)
                for (int j = y; j <= y2; j++)
                    if (!p.HasBuildPermission(i, j, false))
                    {
                        p.SendErrorMessage("Kamu tidak punya izin membangun di area ini.");
                        return false;
                    }

            return true;
        }

        // Kirim perubahan ke semua pemain dalam potongan kecil
        private static void Kirim(int x, int y, int x2, int y2)
        {
            for (int i = x; i <= x2; i += 40)
                for (int j = y; j <= y2; j += 40)
                    TSPlayer.All.SendTileRect((short)i, (short)j,
                        (byte)Math.Min(40, x2 - i + 1), (byte)Math.Min(40, y2 - j + 1));
        }
    }
}
