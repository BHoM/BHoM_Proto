# BHoM_Proto
Protocol Buffers representation of BHoM types

This repo is still in a prototype stage and might drastically change without prior notice, including, but not limited to, what types are included, how the files are structured, how properties are handled as well as their order and numbering.

## Contents

| Path | What it is |
|---|---|
| `bhom/**/*.proto` | Generated [Protocol Buffers](https://protobuf.dev/) definitions of the oM types. Compile these with `protoc` (or `Grpc.Tools`) for any language. |
| `bhom/options.proto` | Custom options linking each message, field and enum to the C# type, property or enum it represents, e.g. `option (.bhom.message_info).csharp_type = "BH.oM.Structure.Elements.Bar";`. Clients on other platforms can ignore them. |
| `bhom.protoset` | The `.proto` files compiled by `protoc` into a descriptor set. Used by the writer and reader in [Protobuf_Toolkit](https://github.com/BHoM/Protobuf_Toolkit), and read back on each generation so field numbers never change once published. Generated, never edited by hand: review changes in the `.proto` files. |
| `ProtoConfig.json` | Generation settings: which repositories are included, which assemblies share a package, and how particular interfaces are exchanged (`OpenUnionTypes`, `ClosedUnionTypes`, `SkippedUnionTypes`). |
| `GenerationReport.md` | Generated overview of the files, their imports, and how properties typed as interfaces were handled. |
| `.ci/Generation` | Console app that generates all of the above from the installed oM assemblies. |
| `.ci/unit-tests` | Tests that compile all `.proto` files with `protoc`, check `bhom.protoset` is up to date, and round trip a dummy object of every type through the protobuf writer and reader. |

Currently only the core object model ([BHoM/BHoM](https://github.com/BHoM/BHoM)) is included.

## How the files are organised

Each type has a file of its own, mirroring the C# repository. Each namespace is a package, in a folder of the same path: the namespace below `BH.oM` in snake case. For example `BH.oM.Structure.Elements.Bar` is `bhom/structure/elements/bar.proto` in package `bhom.structure.elements`. Every folder holds the files of exactly one package, as [Buf](https://buf.build/docs/lint/rules/#package_directory_match) expects, and sub-namespaces are subfolders.

Protobuf does not allow files to import each other in a loop, so types that reference each other in a loop share a file, named after the interface of the loop. Interface files drop the leading `I` (`ICurve` is in `curve.proto`) unless a type of that name is in the same package (`IBHoMObject` stays `i_bhom_object.proto` next to `bhom_object.proto`). These are mostly an interface whose union lists an implementation that holds the interface again, e.g. `ICurve`, `PolyCurve` and `BoundaryCurve` are all in `bhom/geometry/curve.proto`. A loop across namespaces is in the package of their common parent namespace: `BH.oM.Test.Results.TestResult` is in `bhom/test/test_information.proto`, package `bhom.test`. `GenerationReport.md` lists the files holding more than one type.

Helper messages (for nested lists, dictionaries with keys protobuf maps cannot hold, and tuples) also get a file of their own, in the package that uses them, e.g. `bhom/geometry/list_of_double.proto`.

`"SplitByNamespace": false` in `ProtoConfig.json` gives one package per assembly instead, e.g. `bhom.structure` in `bhom/structure`. `ProtoConfig.json` can also place several assemblies in a shared package, but none do at the moment.

Interfaces and abstract classes become a union message with a `oneof value` over their implementations. Unions are resolved per assembly: an interface whose implementations live in other assemblies is handled in one of these ways (see `GenerationReport.md` for every case):
- **`google.protobuf.Any`** for the interfaces in `OpenUnionTypes`: `IFragment` (so `Fragments` is `repeated google.protobuf.Any fragments = 3`), `IMaterialProperties` and `IElementM`. The field carries an `any_of` option naming the interface, e.g. `[(.bhom.field_info) = { property: "Fragments" any_of: "BH.oM.Base.IFragment" }]`. Any message whose C# type implements the interface can go in it. The BHoM reader ignores, with a warning, values that don't implement it, and values whose type is not in any loaded schema.
- **A closed union** for the interfaces in `ClosedUnionTypes`: `IGeometry` only covers the types in Geometry_oM. Implementations in other assemblies (`RenderMesh` and `RenderPoint` in Graphics_oM) are not exchanged.
- Otherwise, a union defined in the package that uses it, or the union of the interface itself with a `google.protobuf.Any other = 50000` slot for implementations in other assemblies (e.g. `IBHoMObject`).

Some types are not generated at all, because they only make sense in C#:
- **C# exceptions and attributes:** always left out.
- **`ExcludedTypes` in `ProtoConfig.json`:** currently `BH.oM.Data.Collections.Table`.
- **`ExcludedNamespaces`, including their sub-namespaces:** currently `BH.oM.Programming`.

A property using an excluded type is not exchanged, and a union leaves the type out. The only properties still not exchanged are delegates (`Func<…>`) on `ComparisonFunctions` and `DiffingConfig`, and `UnitTest.Method` (a `MethodBase`).

Field numbers never change once published. Properties that are not exchanged, or no longer exist, keep their numbers as `reserved`, recorded with `option (.bhom.message_info).reserved_member = "<property>=<number>";`.

Types, namespaces and properties renamed in the BHoM versioning upgrades (`C:\ProgramData\BHoM\Upgrades`) keep the numbers of their old names, including their slots in unions. Upgrades from the `bhom_version` of the previous `bhom.protoset` up to the current BHoM version are applied, and `GenerationReport.md` lists the renames carried over. A name that still exists as a C# type or property is never renamed.

All custom options of one kind are fields of one options message (`MessageInfo`, `FieldInfo`, `EnumInfo`, `EnumValueInfo`, `SchemaInfo` in `bhom/options.proto`), attached with a single extension number, so new options never need a new number.

The BHoM version the schema was generated from is only written in `bhom/options.proto`: as a header comment, and as the file option `option (.bhom.schema_info).bhom_version = "10.0";`, which is also in `bhom.protoset`. Every generated file imports `options.proto`, so the version travels with any copy of the schema, and a new BHoM release does not change every file.

`Description` attributes become leading comments on messages, fields and enum values, which protoc keeps as documentation in the code it generates. The `DisplayText` of an enum value becomes an option, e.g. `SYMMETRY_ASYMMETRIC = 0 [(.bhom.enum_value_info).display_text = "Non-symmetric"];`, so it can also be read from the compiled schema.

## Reading and writing objects

The writer and reader live in [Protobuf_Toolkit](https://github.com/BHoM/Protobuf_Toolkit):
- `obj.ToProtobuf()` and `bytes.FromProtobuf(type)`: plain messages. The reader needs to know the type, as with any protobuf message (in gRPC the service definition provides it).
- `obj.ToProtobufAny()` and `bytes.FromProtobufAny()`: the message wrapped in a `google.protobuf.Any`, whose type url names the message, so it can be read back without knowing the type.

When no schema file is given, the installed schema holding the type is used. Schemas are installed as `<RootPackage>.protoset` in `C:\ProgramData\BHoM\Resources\Protobuf`.

## Regenerating

Build [Protobuf_Toolkit](https://github.com/BHoM/Protobuf_Toolkit) so its assemblies are in `C:\ProgramData\BHoM\Assemblies`, then run:

```
dotnet run --project .ci/Generation/ProtoGeneration/ProtoGeneration/ProtoGeneration.csproj
```

This writes the `.proto` files, compiles them into `bhom.protoset`, and installs that in the BHoM resources folder. Add `--no-install` to only write the files in the repository.

Test with:

```
dotnet test .ci/unit-tests/BHoM_Proto_Tests/BHoM_Proto_Tests.sln
```
