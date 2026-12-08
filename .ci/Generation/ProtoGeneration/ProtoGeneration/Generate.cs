/*
 * This file is part of the Buildings and Habitats object Model (BHoM)
 * Copyright (c) 2015 - 2026, the respective contributors. All rights reserved.
 *
 * Each contributor holds copyright over their respective contributions.
 * The project versioning (Git) records all such contribution source information.
 *
 *
 * The BHoM is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Lesser General Public License as published by
 * the Free Software Foundation, either version 3.0 of the License, or
 * (at your option) any later version.
 *
 * The BHoM is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public License
 * along with this code. If not, see <https://www.gnu.org/licenses/lgpl-3.0.html>.
 */

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BH.oM.Adapters.Protobuf;

namespace ProtoGeneration
{
    public static class Generate
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        // Root folder of the BHoM_Proto repository.
        public static string Path { get; set; }

        public const string ConfigFileName = "ProtoConfig.json";

        public const string ReportFileName = "GenerationReport.md";

        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        // The generation settings live in the repository, so the scope and the file groups can be changed without changing code.
        public static ProtoConfig LoadConfig()
        {
            string file = System.IO.Path.Combine(Path, ConfigFileName);
            if (!File.Exists(file))
            {
                Console.WriteLine($"No {ConfigFileName} found, writing the default settings.");
                ProtoConfig config = DefaultConfig();
                WriteJson(file, config);
                return config;
            }

            return BH.Engine.Serialiser.Convert.FromJson(File.ReadAllText(file)) as ProtoConfig;
        }

        /***************************************************/

        // The compiled descriptor set of the generated files, e.g. bhom.protoset.
        // It also holds the published field numbers that the next generation must keep.
        public static string SchemaFile(ProtoConfig config)
        {
            return System.IO.Path.Combine(Path, $"{config.RootPackage}.protoset");
        }

        /***************************************************/

        public static void WriteResult(ProtoGenerationResult result, ProtoConfig config)
        {
            // Clean the generated folder so files of removed groups or assemblies disappear.
            string protoFolder = System.IO.Path.Combine(Path, config.RootPackage);
            if (Directory.Exists(protoFolder))
                Directory.Delete(protoFolder, true);

            foreach (ProtoFile file in result.Files)
            {
                string path = System.IO.Path.Combine(Path, file.Path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                File.WriteAllText(path, file.Content);
            }

            File.WriteAllText(System.IO.Path.Combine(Path, ReportFileName), Report(result));
        }

        /***************************************************/

        // Compiles the generated files with protoc into the descriptor set the BHoM writer and reader load.
        public static bool CompileSchema(ProtoGenerationResult result, ProtoConfig config, out string errors)
        {
            string protoc = System.IO.Path.Combine(AppContext.BaseDirectory, "protoc", "protoc.exe");
            string include = System.IO.Path.Combine(AppContext.BaseDirectory, "protoc", "include");

            // One file per type gives too many paths for a command line: protoc reads them from a response file, one argument per line.
            string arguments = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"protoc_{Guid.NewGuid()}.args");
            File.WriteAllLines(arguments, new[] { "-I.", "-I" + include, "--include_imports", "--descriptor_set_out=" + SchemaFile(config) }
                .Concat(result.Files.Select(f => f.Path)));

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = protoc,
                WorkingDirectory = Path,
                Arguments = $"\"@{arguments}\"",
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };

            using Process process = Process.Start(startInfo);
            errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            File.Delete(arguments);
            return process.ExitCode == 0;
        }

        /***************************************************/

        // Copies the descriptor set to the BHoM resources folder, where ToProtobuf and FromProtobuf find it when no schema file is given.
        public static string InstallSchema(ProtoConfig config)
        {
            string folder = BH.Engine.Adapters.Protobuf.Query.SchemaFolder();
            Directory.CreateDirectory(folder);
            string target = System.IO.Path.Combine(folder, System.IO.Path.GetFileName(SchemaFile(config)));
            File.Copy(SchemaFile(config), target, true);
            return target;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static ProtoConfig DefaultConfig()
        {
            return new ProtoConfig
            {
                OrganisationsToInclude = new List<string> { "BHoM" },
                RepositoriesToInclude = new List<string> { "BHoM/BHoM" },
                RootPackage = "bhom",
                ConsumerSideUnions = true,
                // One package per namespace (SplitByNamespace defaults to true) and one file per type, with no extra groups.
                FileGroups = new List<ProtoFileGroup>(),
                SkippedUnionTypes = new List<string>(),
                // Open sets of implementations, spread over many files and toolkits: exchanged as google.protobuf.Any.
                OpenUnionTypes = new List<string> { "BH.oM.Base.IFragment", "BH.oM.Physical.Materials.IMaterialProperties", "BH.oM.Dimensional.IElementM" },
                // Only the implementations in Geometry_oM are exchanged (not e.g. RenderMesh and RenderPoint from Graphics_oM).
                ClosedUnionTypes = new List<string> { "BH.oM.Geometry.IGeometry" },
                // Not exchanged: Table is to be removed from the oM, and programming graphs only make sense in C#.
                // Exceptions and attributes are never generated.
                ExcludedTypes = new List<string> { "BH.oM.Data.Collections.Table" },
                ExcludedNamespaces = new List<string> { "BH.oM.Programming" }
            };
        }

        /***************************************************/

        // BHoM json, indented so changes are easy to review.
        private static void WriteJson(string file, object obj)
        {
            string json = BH.Engine.Serialiser.Convert.ToJson(obj);
            using JsonDocument document = JsonDocument.Parse(json);
            string indented = JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(file, indented.Replace("\r\n", "\n") + "\n");
        }

        /***************************************************/

        // Names of the top level messages and enums of a file.
        private static List<string> Definitions(ProtoFile file)
        {
            return System.Text.RegularExpressions.Regex.Matches(file.Content, @"^(?:message|enum) (\w+)", System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value)
                .ToList();
        }

        /***************************************************/

        private static string Report(ProtoGenerationResult result)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Generation report");
            sb.AppendLine();
            sb.AppendLine("Generated by `.ci/Generation/ProtoGeneration`. Do not edit by hand.");
            sb.AppendLine();
            Version version = typeof(BH.oM.Base.IObject).Assembly.GetName().Version;
            sb.AppendLine($"BHoM version: {version.Major}.{version.Minor} (BHoM.dll {version}), also in `{result.Files[0].Path}` as the `schema_info` file option.");
            sb.AppendLine();
            // Each type has a file of its own, in the folder of its package: the files are summarised per package.
            sb.AppendLine("## Packages");
            sb.AppendLine();
            sb.AppendLine("| Package | Folder | Files | Messages and enums | Assemblies |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (IGrouping<string, ProtoFile> package in result.Files.GroupBy(f => f.Package).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                string folder = System.IO.Path.GetDirectoryName(package.First().Path)?.Replace('\\', '/');
                sb.AppendLine($"| `{package.Key}` | `{folder}` | {package.Count()} | {package.Sum(f => Definitions(f).Count)} | {string.Join(", ", package.SelectMany(f => f.Assemblies).Distinct().OrderBy(a => a, StringComparer.Ordinal))} |");
            }

            sb.AppendLine();
            sb.AppendLine("## Files holding more than one type");
            sb.AppendLine();
            sb.AppendLine("Types that reference each other in a loop share a file, as protobuf files cannot import each other in a loop.");
            sb.AppendLine();
            sb.AppendLine("| File | Package | Messages and enums |");
            sb.AppendLine("|---|---|---|");
            foreach (ProtoFile file in result.Files.Where(f => f.Package != result.Files[0].Package && Definitions(f).Count > 1))
                sb.AppendLine($"| `{file.Path}` | `{file.Package}` | {string.Join(", ", Definitions(file).Select(d => $"`{d}`"))} |");

            sb.AppendLine();
            sb.AppendLine($"Import cycles: {(result.ImportCycles.Count == 0 ? "none" : string.Join("; ", result.ImportCycles.Select(c => string.Join(" <-> ", c))))}");
            sb.AppendLine();

            sb.AppendLine("## Renames carried over");
            sb.AppendLine();
            sb.AppendLine("Types, namespaces and properties renamed in the BHoM versioning upgrades since the previous schema keep the field numbers of their old names.");
            sb.AppendLine();
            if (result.Renames == null || result.Renames.Count == 0)
                sb.AppendLine("None in this generation.");
            else
                foreach (string rename in result.Renames.OrderBy(r => r))
                    sb.AppendLine($"- `{rename.Replace(" -> ", "` → `")}`");
            sb.AppendLine();

            sb.AppendLine("## Properties typed as interfaces implemented in other assemblies, or set in ProtoConfig.json");
            sb.AppendLine();
            sb.AppendLine("Unions are resolved per assembly. Every other interface or abstract class used as a property type is a typed union, with a slot for each implementation in its assembly.");
            sb.AppendLine();
            sb.AppendLine("- **Any**: `google.protobuf.Any`, with the `any_of` option naming the interface. Used for `OpenUnionTypes`, and for interfaces without implementations in their own assembly.");
            sb.AppendLine("- **Closed**: the union of the interface itself (`ClosedUnionTypes`). Implementations in other assemblies are not exchanged.");
            sb.AppendLine("- **ConsumerSideUnion**: a union defined in the package of the property owner, covering every implementation.");
            sb.AppendLine("- **TypedWithOther**: the union of the interface itself, with a `google.protobuf.Any other` slot for implementations in other assemblies.");
            sb.AppendLine("- **Skipped**: not exchanged (`SkippedUnionTypes`); the field number is reserved.");
            sb.AppendLine();
            foreach (IGrouping<UnionResolution, PropertyResolution> group in result.Resolutions.GroupBy(r => r.Resolution).OrderBy(g => g.Key))
            {
                sb.AppendLine($"### {group.Key} ({group.Count()})");
                sb.AppendLine();
                foreach (IGrouping<string, PropertyResolution> union in group.GroupBy(r => r.UnionTypeName).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    List<string> properties = union.Select(r => $"{ShortName(r.TypeName)}.{r.PropertyName}").Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
                    string shown = properties.Count > 12 ? string.Join(", ", properties.Take(12)) + $", ... ({properties.Count} in total)" : string.Join(", ", properties);
                    sb.AppendLine($"- `{union.Key}`: {shown}");
                }
                sb.AppendLine();
            }

            sb.AppendLine("Properties typed as attributes, or as .NET types without a protobuf equivalent, are also not exchanged. ");
            sb.AppendLine("Search the .proto files for \"is not exchanged\" to find them: their field numbers are reserved.");

            return sb.ToString().Replace("\r\n", "\n");
        }

        /***************************************************/

        // Type name without namespace and generic assembly details, e.g. BHoMGroup`1 for BH.oM.Base.BHoMGroup`1[[...]].
        private static string ShortName(string fullName)
        {
            int generic = fullName.IndexOf('[');
            string name = generic < 0 ? fullName : fullName.Substring(0, generic);
            return name.Split('.').Last();
        }

        /***************************************************/
    }
}
