// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using EMUI.Format;
using EMUI.Format.Config;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace EMUI.Build {
    /// <summary>
    /// spec/EMUI_CONFIG.md §0의 해석 파이프라인. 이 태스크만 피처 게이팅을 결정하며,
    /// Source Generator는 결과(emui.resolved.json)를 읽어 검증·코드 생성만 합니다.
    /// </summary>
    public sealed class ResolveEmuiFeatures : Task {
        public string? ConfigFile { get; set; }
        public ITaskItem[] EmuiFiles { get; set; } = new ITaskItem[0];
        public string? Preset { get; set; }
        public string? Features { get; set; }
        public string? Optimize { get; set; }

        [Required]
        public string OutputFile { get; set; } = "";

        /// <summary>source-embedded 모드에서만 채워지는 EMUI_USE_* / EMUI_OPT_* 목록 (';' 구분).</summary>
        [Output]
        public string DefineConstants { get; set; } = "";

        [Output]
        public string Mode { get; set; } = "";

        public override bool Execute() {
            var documents = new List<EmuiDocument>();
            foreach (var item in EmuiFiles) {
                var path = item.GetMetadata("FullPath");
                if (string.IsNullOrEmpty(path)) path = item.ItemSpec;
                var bag = new DiagnosticBag(path);
                string text;
                try { text = File.ReadAllText(path, Encoding.UTF8); }
                catch (Exception e) {
                    Log.LogError(null, EmuiDiagnosticCodes.Syntax, null, path, 0, 0, 0, 0, $".emui 파일을 읽을 수 없습니다: {e.Message}");
                    continue;
                }
                documents.Add(EmuiDocument.Load(text, path, bag));
                Report(bag);
            }

            string? confText = null;
            string? confPath = string.IsNullOrWhiteSpace(ConfigFile) ? null : Path.GetFullPath(ConfigFile);
            if (confPath != null) {
                if (File.Exists(confPath)) confText = File.ReadAllText(confPath, Encoding.UTF8);
                else Log.LogError(null, EmuiDiagnosticCodes.Syntax, null, confPath, 0, 0, 0, 0, "EmuiConfigFile로 지정한 emui.conf가 없습니다.");
            }

            var confBag = new DiagnosticBag(confPath ?? "emui.conf");
            var overrides = new ProjectOverrides { Preset = Preset, Features = Features, Optimize = Optimize };
            var resolved = EmuiConfigResolver.Resolve(confText, confPath, overrides, documents, confBag);
            Report(confBag);

            DefineConstants = string.Join(";", resolved.DefineConstants);
            Mode = resolved.Mode == BuildMode.SourceEmbedded ? "source-embedded" : "hub-linked";

            var json = resolved.ToJson();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(OutputFile))!);
            if (!File.Exists(OutputFile) || File.ReadAllText(OutputFile) != json) File.WriteAllText(OutputFile, json, new UTF8Encoding(false));
            return !Log.HasLoggedErrors;
        }

        private void Report(DiagnosticBag bag) {
            foreach (var d in bag.Items) {
                var file = d.File ?? "";
                switch (d.Severity) {
                    case EmuiSeverity.Error:
                        Log.LogError(null, d.Code, null, file, d.Line, d.Column, 0, 0, d.Message);
                        break;
                    case EmuiSeverity.Warning:
                        Log.LogWarning(null, d.Code, null, file, d.Line, d.Column, 0, 0, d.Message);
                        break;
                    default:
                        Log.LogMessage(null, d.Code, null, file, d.Line, d.Column, 0, 0, MessageImportance.High, d.Message);
                        break;
                }
            }
        }
    }
}
