using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GamingTweaker.Core;
using GamingTweaker.Ui;
using Xunit;

namespace GamingTweaker.Tests
{
    public class ChoixTemperatureTests
    {
        private static LectureTemperature L(string m, string n, double? v) { return new LectureTemperature { Materiel = m, Nom = n, Valeur = v }; }

        [Fact]
        public void Processeur_intel_puis_amd()
        {
            Assert.Equal(64.0, ChoixTemperature.Cpu(new[] { L("Cpu", "CPU Core #1", 58), L("Cpu", "CPU Package", 64), L("Cpu", "Core Max", 66) }));
            Assert.Equal(71.0, ChoixTemperature.Cpu(new[] { L("Cpu", "CCD1 (Tdie)", 69), L("Cpu", "Core (Tctl/Tdie)", 71) }));
            Assert.Equal(69.0, ChoixTemperature.Cpu(new[] { L("Cpu", "Inconnu A", 60), L("Cpu", "Inconnu B", 69) }));
        }

        [Fact]
        public void Carte_dediee_avant_integree_et_valeurs_absurdes_ignorees()
        {
            var l = new[] { L("GpuIntel", "GPU Core", 50), L("GpuNvidia", "GPU Hot Spot", 80), L("GpuNvidia", "GPU Core", 72) };
            Assert.Equal(72.0, ChoixTemperature.Gpu(l));
            Assert.Null(ChoixTemperature.Cpu(new[] { L("Cpu", "CPU Package", 0), L("Cpu", "Core Max", 255), L("Cpu", "Core Average", null) }));
            Assert.Null(ChoixTemperature.Gpu(new LectureTemperature[0]));
        }
    }
}
