using System;
using System.Collections.Generic;
using System.Management;

namespace AstroHybrid.App.Services
{
    // Sizes the renderer's CPU work to the processor. The runtime's defaults (six draw-preparation workers, two
    // of them spinning hot, a whole core reserved for the command processor, spin-waits on every hand-off) were
    // tuned on 12-thread CPUs. On CPUs with 8 or fewer hardware threads those threads compete with the game's own
    // job threads for cores, and every spin-wait steals time the game needs.
    public static class CpuProfile
    {
        private static int? _physical;

        public static int LogicalProcessors => System.Environment.ProcessorCount;

        public static int PhysicalCores
        {
            get
            {
                if (_physical == null)
                {
                    int cores = 0;
                    try
                    {
                        using var searcher = new ManagementObjectSearcher("SELECT NumberOfCores FROM Win32_Processor");
                        foreach (var o in searcher.Get()) cores += Convert.ToInt32(o["NumberOfCores"]);
                    }
                    catch { }
                    _physical = cores > 0 ? cores : LogicalProcessors;
                }
                return _physical.Value;
            }
        }

        public enum Tier { Large, Medium, Small }

        // Large: 12+ threads (the runtime's defaults fit). Medium: 8-11. Small: fewer than 8.
        public static Tier For(int threads) => threads >= 12 ? Tier.Large : threads >= 8 ? Tier.Medium : Tier.Small;

        public static string Describe()
        {
            return For(LogicalProcessors) switch
            {
                Tier.Large => "runtime defaults fit this CPU",
                Tier.Medium => $"tuned for {LogicalProcessors} threads",
                _ => $"tuned for {LogicalProcessors} threads",
            };
        }

        // Environment for the game. Only names the runtime reads (checked against kyty_gpu.dll's strings); each
        // value is set only when the player has not set it, so a variable from outside still wins.
        public static Dictionary<string, string> Variables(int threads, int physicalCores)
        {
            var env = new Dictionary<string, string>();
            var tier = For(threads);
            if (tier == Tier.Large) return env;

            bool smt = threads > physicalCores;
            // Draw preparation: fewer helpers, one hot, short spins (they otherwise burn cores the game's job
            // threads need), and let the command processor take work back instead of waiting on a busy helper.
            env["KYTY_DRAW_PREP_WORKERS"] = tier == Tier.Medium ? "4" : "2";
            env["KYTY_DRAW_PREP_HOT"] = "1";
            env["KYTY_DRAW_PREP_SPIN_US"] = "4";
            env["KYTY_DRAW_PREP_COLD_SPIN_US"] = "0";
            env["KYTY_DRAW_PREP_STEAL"] = "1";
            // Background pipeline/shader threads: half the hardware threads at most, so compiling during play
            // does not starve the game.
            var bg = Math.Max(2, threads / 2).ToString();
            foreach (var name in new[] { "KYTY_PIPELINE_PREFETCH_THREADS", "KYTY_PIPELINE_PREWARM_THREADS", "KYTY_PIPELINE_SKIP_THREADS",
                                         "KYTY_PIPELINE_FAST_FIRST_THREADS", "KYTY_PIPELINE_JOURNAL_THREADS", "KYTY_SHADER_PRECOMPILE_THREADS" })
                env[name] = bg;
            // Without SMT a reserved core is a whole eighth of the CPU taken from the game: keep it, but do not
            // re-pin and re-assert the reservation every frame.
            if (!smt)
            {
                env["KYTY_CPU_RESERVE_REASSERT"] = "0";
                env["KYTY_CPU_RESERVE_REPIN"] = "0";
            }
            return env;
        }
    }
}
