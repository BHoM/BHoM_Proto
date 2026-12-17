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
using System.Reflection;
using BH.Engine.Adapters.Protobuf;
using BH.Engine.Base;
using BH.oM.Adapters.Protobuf;
using BH.oM.Base;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using BH.Engine.Adapters.Protobuf.Objects;

namespace BH.Test.Proto
{
    public class ProtoTests
    {
        /***************************************************/
        /**** Test Methods - Schema                     ****/
        /***************************************************/

        [Test]
        [Description("Checks that all generated .proto files compile with protoc, which also catches circular imports and naming clashes.")]
        public void ProtoFilesCompile()
        {
            bool success = CompileProtoFiles(out byte[] _, out string errors);
            Assert.That(success, Is.True, errors);
        }

        /***************************************************/

        [Test]
        [Description("Checks that the committed descriptor set is the compiled version of the committed .proto files.")]
        public void CompiledSchemaIsUpToDate()
        {
            Assume.That(CompileProtoFiles(out byte[] compiled, out string errors), Is.True, errors);
            Assert.That(compiled, Is.EqualTo(File.ReadAllBytes(SchemaFile)),
                $"{Path.GetFileName(SchemaFile)} does not match the .proto files. Run the generation again.");
        }

        /***************************************************/

        [Test]
        [Description("Checks that the schema installed in the BHoM resources folder, used when no schema file is given, is the one in this repository.")]
        public void InstalledSchemaMatchesRepository()
        {
            string installed = Path.Combine(BH.Engine.Adapters.Protobuf.Query.SchemaFolder(), Path.GetFileName(SchemaFile));
            Assert.That(File.Exists(installed), Is.True, $"No schema installed at {installed}. Run the generation without --no-install.");
            Assert.That(File.ReadAllBytes(installed), Is.EqualTo(File.ReadAllBytes(SchemaFile)),
                "The installed schema differs from the one in the repository. Run the generation again.");
        }

        /***************************************************/
        /**** Test Methods - Round trips                ****/
        /***************************************************/

        [TestCaseSource(nameof(MessageTypes))]
        [Description("Writes a dummy object of each type to protobuf and reads it back with the schema of this repository, and checks that the result equals the original, ignoring the properties that are not exchanged.")]
        public void RoundTrip(Type type)
        {
            IObject original = Dummy(type);

            BH.Engine.Base.Compute.ClearCurrentEvents();
            byte[] bytes = original.ToProtobuf(SchemaFile);
            Assert.That(bytes, Is.Not.Null, $"Could not write {type.Name} to protobuf. {Events()}");

            IObject result = bytes.FromProtobuf(type, SchemaFile);
            AssertEqual(original, result);
        }

        /***************************************************/

        [TestCaseSource(nameof(MessageTypes))]
        [Description("Writes a dummy object of each type to a google.protobuf.Any and reads it back without giving the type or the schema, which are found from the installed schemas.")]
        public void RoundTripAnyWithInstalledSchema(Type type)
        {
            IObject original = Dummy(type);

            BH.Engine.Base.Compute.ClearCurrentEvents();
            byte[] bytes = original.ToProtobufAny();
            Assert.That(bytes, Is.Not.Null, $"Could not write {type.Name} to protobuf. {Events()}");

            IObject result = bytes.FromProtobufAny();
            AssertEqual(original, result);
        }

        /***************************************************/

        [TestCase(null)]
        [TestCase("")]
        [TestCase("text")]
        [Description("Checks that a null string, an empty string and a set string are all kept apart by a round trip, with the compiled and the reference reader.")]
        public void StringPresenceRoundTrip(string name)
        {
            BHoMObject original = new BHoMObject { Name = name };

            BH.Engine.Base.Compute.ClearCurrentEvents();
            byte[] bytes = original.ToProtobuf(SchemaFile);
            Assert.That(bytes, Is.EqualTo(original.ToProtobufReflection(SchemaFile)), "The compiled and reference writers differ.");

            Assert.That(((BHoMObject)bytes.FromProtobuf(typeof(BHoMObject), SchemaFile)).Name, Is.EqualTo(name), "Compiled reader.");
            Assert.That(((BHoMObject)bytes.FromProtobufReflection(typeof(BHoMObject), SchemaFile)).Name, Is.EqualTo(name), "Reference reader.");
        }

        /***************************************************/

        [Test]
        [Description("Checks that a dictionary whose values are two-dimensional arrays, Speaker.Directivity, keeps its keys and matrices through a round trip, with the compiled and the reference writer and reader.")]
        public void DictionaryOfMatricesRoundTrip()
        {
            Type speakerType = MessageTypes().Single(t => t.FullName == "BH.oM.Acoustic.Speaker");
            PropertyInfo directivity = speakerType.GetProperty("Directivity");
            Type frequencyType = directivity.PropertyType.GetGenericArguments()[0];

            // Two frequencies with matrices of different shapes, including values that are easy to lose.
            Dictionary<object, double[,]> expected = new Dictionary<object, double[,]>
            {
                { Enum.GetValues(frequencyType).GetValue(1), new double[,] { { 1, 2, 3 }, { 4, 5, 6 } } },
                { Enum.GetValues(frequencyType).GetValue(2), new double[,] { { -0.0, double.NaN }, { double.PositiveInfinity, 0.5 }, { 7, 8 } } },
            };

            IObject original = (IObject)Activator.CreateInstance(speakerType);
            System.Collections.IDictionary values = (System.Collections.IDictionary)directivity.GetValue(original);
            foreach (KeyValuePair<object, double[,]> kvp in expected)
                values.Add(kvp.Key, kvp.Value);

            byte[] bytes = original.ToProtobuf(SchemaFile);
            Assert.That(bytes, Is.EqualTo(original.ToProtobufReflection(SchemaFile)), "The compiled and reference writers differ.");

            foreach ((string reader, IObject result) in new[] { ("Compiled reader", bytes.FromProtobuf(speakerType, SchemaFile)), ("Reference reader", bytes.FromProtobufReflection(speakerType, SchemaFile)) })
            {
                System.Collections.IDictionary read = (System.Collections.IDictionary)directivity.GetValue(result);
                Assert.That(read.Count, Is.EqualTo(expected.Count), reader);
                foreach (KeyValuePair<object, double[,]> kvp in expected)
                    Assert.That(read[kvp.Key], Is.EqualTo(kvp.Value), $"{reader}: matrix of {kvp.Key}.");
            }
        }

        /***************************************************/
        /**** Test Methods - Compiled writer            ****/
        /***************************************************/

        [TestCaseSource(nameof(MessageTypes))]
        [Description("Checks that the compiled writer used by ToProtobuf and ToProtobufAny produces exactly the same bytes as the reflection writer, the readable reference of the encoding.")]
        public void CompiledWriterMatchesReference(Type type)
        {
            IObject original = Dummy(type);

            BH.Engine.Base.Compute.ClearCurrentEvents();
            Assert.That(original.ToProtobuf(SchemaFile), Is.EqualTo(original.ToProtobufReflection(SchemaFile)), $"Plain message of {type.Name}. {Events()}");
            Assert.That(original.ToProtobufAny(SchemaFile), Is.EqualTo(original.ToProtobufAnyReflection(SchemaFile)), $"Any of {type.Name}. {Events()}");
        }

        /***************************************************/

        [TestCaseSource(nameof(MessageTypes))]
        [Description("Checks that the compiled reader used by FromProtobuf and FromProtobufAny reads the same object as the reflection reader, the readable reference of the decoding.")]
        public void CompiledReaderMatchesReference(Type type)
        {
            IObject original = Dummy(type);

            BH.Engine.Base.Compute.ClearCurrentEvents();
            byte[] bytes = original.ToProtobuf(SchemaFile);
            IObject reference = bytes.FromProtobufReflection(type, SchemaFile);
            Assume.That(reference, Is.Not.Null, $"The reference reader could not read {type.Name}. {Events()}");
            AssertEqual(reference, bytes.FromProtobuf(type, SchemaFile));

            byte[] anyBytes = original.ToProtobufAny(SchemaFile);
            AssertEqual(anyBytes.FromProtobufAnyReflection(SchemaFile), anyBytes.FromProtobufAny(SchemaFile));
        }

        /***************************************************/

        [TestCaseSource(nameof(MessageTypes))]
        [Description("Checks that every field the compiled writer writes, nested messages included, has the wire type of the field type declared in the schema. " +
            "The generator declares the scalar fields with Query.ProtoScalarType while the codecs list their own encodings, so this keeps the two aligned; the round trips then hold the reader to the same encoding.")]
        public void WireTypesMatchSchema(Type type)
        {
            IObject original = Dummy(type);

            BH.Engine.Base.Compute.ClearCurrentEvents();
            byte[] bytes = original.ToProtobuf(SchemaFile);
            Assume.That(bytes, Is.Not.Null, $"Could not write {type.Name} to protobuf. {Events()}");

            List<string> mismatches = new List<string>();
            CheckWireTypes(bytes, ProtoSchema.Find(type, SchemaFile).MessageOf(type), mismatches);
            Assert.That(mismatches, Is.Empty, $"{type.Name} has fields written with another wire type than declared:\n{string.Join("\n", mismatches.Distinct())}");
        }

        /***************************************************/
        /**** Test Data                                 ****/
        /***************************************************/

        public static IEnumerable<Type> MessageTypes()
        {
            LoadAssemblies();
            return BH.Engine.Adapters.Protobuf.Query.TypesInSchema(SchemaFile)
                .Select(name => BH.Engine.Base.Create.Type(name, true, true))
                .Where(t => t != null && t.IsClass && !t.IsAbstract && typeof(IObject).IsAssignableFrom(t));
        }

        /***************************************************/
        /**** Private Helpers - Round trip              ****/
        /***************************************************/

        private static IObject Dummy(Type type)
        {
            IObject original = null;
            try
            {
                Dummies.TryGetValue(type, out original);
            }
            catch (Exception e)
            {
                Assert.Inconclusive($"Could not create the dummy objects: {e.Message}");
            }

            Assume.That(original, Is.Not.Null, $"No dummy {type.Name} could be created.");

            // Safety net: the dummies only use types of the schema to fill interface properties, so this should never trigger.
            List<string> outOfScope = OutOfScopeTypes(original).ToList();
            if (outOfScope.Count > 0)
                Assert.Inconclusive($"The dummy {type.Name} contains types outside the generated scope: {string.Join(", ", outOfScope)}");

            return original;
        }

        /***************************************************/

        // One dummy per type of the schema, created in a single call so that properties typed as interfaces or abstract classes
        // are only filled with implementations that are part of the schema. DummyObject(type) would pick any loaded implementation,
        // including toolkit types outside the generated scope.
        private static Dictionary<Type, IObject> Dummies => m_Dummies ??= CreateDummies();

        private static Dictionary<Type, IObject> CreateDummies()
        {
            Output<List<object>, List<Type>> result = BH.Engine.Test.Compute.DummyObjects(MessageTypes().ToList());
            return result.Item1
                .OfType<IObject>()
                .GroupBy(d => d.GetType())
                .ToDictionary(g => g.Key, g => g.First());
        }

        private static Dictionary<Type, IObject> m_Dummies;

        /***************************************************/

        private static void AssertEqual(IObject original, IObject result)
        {
            string name = original.GetType().Name;
            Assert.That(result, Is.Not.Null, $"Could not read {name} from protobuf. {Events()}");
            Assert.That(result.GetType(), Is.EqualTo(original.GetType()), $"{name} was read back as a {result.GetType().Name}.");

            // Geometry hashing needs Geometry_Engine: compare property by property instead.
            ComparisonConfig comparison = new ComparisonConfig { PropertyExceptions = NotExchanged.ToList(), UseGeometryHash = false };
            Assert.That(result.Hash(comparison), Is.EqualTo(original.Hash(comparison)),
                $"{name} changed in the round trip. {Events()}\nOriginal: {BH.Engine.Serialiser.Convert.ToJson(original)}\nResult:   {BH.Engine.Serialiser.Convert.ToJson(result)}");
        }

        /***************************************************/

        // oM types reachable through the exchanged properties that have no generated definition.
        private static IEnumerable<string> OutOfScopeTypes(object obj)
        {
            HashSet<string> exceptions = new HashSet<string>(NotExchanged);
            HashSet<object> visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            HashSet<string> result = new HashSet<string>();
            Stack<object> stack = new Stack<object>(new[] { obj });

            while (stack.Count > 0)
            {
                object current = stack.Pop();
                if (current == null || current is string || current.GetType().IsPrimitive || !visited.Add(current))
                    continue;

                Type type = current.GetType();
                if (current is System.Collections.IDictionary dictionary)
                {
                    foreach (System.Collections.DictionaryEntry entry in dictionary)
                    {
                        stack.Push(entry.Key);
                        stack.Push(entry.Value);
                    }
                    continue;
                }

                if (current is System.Collections.IEnumerable enumerable && !(current is IObject))
                {
                    foreach (object item in enumerable)
                        stack.Push(item);
                    continue;
                }

                if (type.IsGenericType && type.FullName.StartsWith("System.Tuple`"))
                {
                    foreach (PropertyInfo item in type.GetProperties())
                        stack.Push(item.GetValue(current));
                    continue;
                }

                if (!(current is IObject))
                    continue;

                if (!TypesInSchema.Contains(type.FullName))
                    result.Add(type.FullName);

                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.GetIndexParameters().Length == 0 && !exceptions.Contains(property.Name))
                        stack.Push(property.GetValue(current));
                }
            }

            return result;
        }

        /***************************************************/

        private static string Events()
        {
            List<string> messages = BH.Engine.Base.Query.CurrentEvents().Select(e => $"{e.Type}: {e.Message}").Distinct().ToList();
            return messages.Count == 0 ? "" : "Events: " + string.Join(" | ", messages);
        }

        /***************************************************/
        /**** Private Helpers - Wire types              ****/
        /***************************************************/

        // Walks the fields of an encoded message, and of the messages nested in it, against their descriptors.
        private static void CheckWireTypes(byte[] bytes, MessageDescriptor message, List<string> mismatches)
        {
            CodedInputStream input = new CodedInputStream(bytes);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                int number = WireFormat.GetTagFieldNumber(tag);
                WireFormat.WireType wireType = WireFormat.GetTagWireType(tag);
                FieldDescriptor field = message.FindFieldByNumber(number);
                if (field == null)
                {
                    mismatches.Add($"{message.FullName}: field {number} is not in the schema.");
                    input.SkipLastField();
                    continue;
                }

                // Repeated numbers, bools and enums can be packed into one length-delimited field.
                bool packed = field.IsRepeated && wireType == WireFormat.WireType.LengthDelimited;
                if (wireType != WireTypeOf(field.FieldType) && !packed)
                {
                    mismatches.Add($"{field.FullName} is declared {field.FieldType} but was written as {wireType}.");
                    input.SkipLastField();
                }
                else if (field.FieldType == FieldType.Message)
                {
                    CheckWireTypes(input.ReadBytes().ToByteArray(), field.MessageType, mismatches);
                }
                else
                {
                    input.SkipLastField();
                }
            }
        }

        /***************************************************/

        private static WireFormat.WireType WireTypeOf(FieldType fieldType)
        {
            switch (fieldType)
            {
                case FieldType.Double:
                case FieldType.Fixed64:
                case FieldType.SFixed64:
                    return WireFormat.WireType.Fixed64;
                case FieldType.Float:
                case FieldType.Fixed32:
                case FieldType.SFixed32:
                    return WireFormat.WireType.Fixed32;
                case FieldType.String:
                case FieldType.Bytes:
                case FieldType.Message:
                    return WireFormat.WireType.LengthDelimited;
                case FieldType.Group:
                    return WireFormat.WireType.StartGroup;
                default:
                    return WireFormat.WireType.Varint;
            }
        }

        /***************************************************/
        /**** Private Helpers - Schema                  ****/
        /***************************************************/

        private static string RootFolder => AppContext.BaseDirectory.Split(".ci")[0];

        private static ProtoConfig Config => m_Config ??= BH.Engine.Serialiser.Convert.FromJson(File.ReadAllText(Path.Combine(RootFolder, "ProtoConfig.json"))) as ProtoConfig;

        private static string SchemaFile => Path.Combine(RootFolder, $"{Config.RootPackage}.protoset");

        private static HashSet<string> TypesInSchema => m_TypesInSchema ??= new HashSet<string>(BH.Engine.Adapters.Protobuf.Query.TypesInSchema(SchemaFile));

        // Properties not part of the exchange, e.g. Fragments, across all types of the schema.
        private static IEnumerable<string> NotExchanged => m_NotExchanged ??= TypesInSchema
            .Select(name => BH.Engine.Base.Create.Type(name, true, true))
            .Where(t => t != null)
            .SelectMany(t => t.NotExchangedProperties(SchemaFile))
            .Distinct()
            .ToList();

        private static ProtoConfig m_Config;

        private static HashSet<string> m_TypesInSchema;

        private static List<string> m_NotExchanged;

        /***************************************************/

        private static bool CompileProtoFiles(out byte[] descriptorSet, out string errors)
        {
            string protoc = Path.Combine(AppContext.BaseDirectory, "protoc", "protoc.exe");
            string include = Path.Combine(AppContext.BaseDirectory, "protoc", "include");
            string output = Path.Combine(Path.GetTempPath(), "BHoM_Proto_Tests", Guid.NewGuid().ToString(), "schema.protoset");
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            // Same order as the generation: options.proto first, then the other files by path.
            string optionsFile = Config.RootPackage + "/options.proto";
            List<string> files = Directory.GetFiles(Path.Combine(RootFolder, Config.RootPackage), "*.proto", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(RootFolder, f).Replace('\\', '/'))
                .OrderBy(f => f == optionsFile ? 0 : 1)
                .ThenBy(f => f, StringComparer.Ordinal)
                .ToList();

            // One file per type gives too many paths for a command line: protoc reads them from a response file, one argument per line.
            string arguments = Path.Combine(Path.GetDirectoryName(output), "protoc.args");
            File.WriteAllLines(arguments, new[] { "-I.", "-I" + include, "--include_imports", "--descriptor_set_out=" + output }.Concat(files));

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = protoc,
                WorkingDirectory = RootFolder,
                Arguments = $"\"@{arguments}\"",
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };

            using Process process = Process.Start(startInfo);
            errors = process.StandardError.ReadToEnd();
            process.WaitForExit();

            descriptorSet = process.ExitCode == 0 ? File.ReadAllBytes(output) : null;
            return process.ExitCode == 0;
        }

        /***************************************************/

        private static void LoadAssemblies()
        {
            foreach (string file in Directory.GetFiles(BH.Engine.Base.Query.BHoMFolder(), "*.dll"))
            {
                if (!Path.GetFileNameWithoutExtension(file).IsOmAssembly())
                    continue;

                try
                {
                    Assembly.LoadFrom(file);
                }
                catch
                {
                    // Assemblies that cannot be loaded in this runtime are out of scope.
                }
            }
        }

        /***************************************************/
    }
}
