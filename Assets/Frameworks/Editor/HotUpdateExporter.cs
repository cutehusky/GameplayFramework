using System;
using System.IO;
using System.Linq;
using HybridCLR;
using HybridCLR.Commands;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Frameworks.Editor
{
    public static class HotUpdateExporter
    {
        private const string OutputFolder = "Assets/HotReloadBuild";
        private const string GroupName = "HotUpdate";

        [MenuItem("Tools/Hot Update/Compile and Export DLLs")]
        public static void CompileAndExport()
        {
            CompileDllCommand.CompileDllActiveBuildTarget();
            Export();
        }

        [MenuItem("Tools/Hot Update/Export Existing DLLs")]
        public static void Export()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
                throw new InvalidOperationException("Create Addressables settings before exporting hot-update DLLs.");

            var target = EditorUserBuildSettings.activeBuildTarget;
            var sourceFolder = SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            var assemblyFiles = SettingsUtil.HotUpdateAssemblyFilesExcludePreserved;
            if (assemblyFiles.Count == 0)
                throw new InvalidOperationException("No hot-update assemblies are configured in HybridCLR settings.");

            // Check all inputs before overwriting any previously exported DLLs.
            foreach (var assemblyFile in assemblyFiles)
            {
                var sourcePath = Path.Combine(sourceFolder, assemblyFile);
                if (!File.Exists(sourcePath))
                    throw new FileNotFoundException(
                        $"Hot-update DLL not found for {target}. Run Compile and Export DLLs first.", sourcePath);
            }

            var outputPath = Path.Combine(SettingsUtil.ProjectDir, OutputFolder);
            Directory.CreateDirectory(outputPath);
            foreach (var assemblyFile in assemblyFiles)
            {
                File.Copy(Path.Combine(sourceFolder, assemblyFile),
                    Path.Combine(outputPath, assemblyFile + ".bytes"), true);
            }

            // Discover the output folder before explicitly reimporting each copied DLL.
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            foreach (var assemblyFile in assemblyFiles)
            {
                var assetPath = OutputFolder + "/" + assemblyFile + ".bytes";
                AssetDatabase.ImportAsset(assetPath,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

                var importedAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
                var sourceBytes = File.ReadAllBytes(Path.Combine(sourceFolder, assemblyFile));
                if (importedAsset == null || !importedAsset.bytes.SequenceEqual(sourceBytes))
                    throw new InvalidOperationException($"Imported hot-update DLL does not match compiled output: {assetPath}");
            }

            var group = settings.FindGroup(GroupName);
            if (group == null)
            {
                group = settings.CreateGroup(GroupName, false, false, true, null,
                    typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
                var bundledSchema = group.GetSchema<BundledAssetGroupSchema>();
                bundledSchema.UseDefaultSchemaSettings = false;
                bundledSchema.IncludeInBuild = true;
                bundledSchema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
                bundledSchema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
                bundledSchema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
                group.GetSchema<ContentUpdateGroupSchema>().StaticContent = false;
            }

            settings.AddLabel(GroupName);
            foreach (var assemblyFile in assemblyFiles)
            {
                var address = assemblyFile + ".bytes";
                var assetPath = OutputFolder + "/" + address;
                var guid = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(guid))
                    throw new InvalidOperationException($"Failed to import hot-update DLL: {assetPath}");

                var entry = settings.CreateOrMoveEntry(guid, group);
                entry.SetAddress(address);
                entry.SetLabel(GroupName, true);
            }

            EditorUtility.SetDirty(group);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HotUpdate] Exported and verified imports of {assemblyFiles.Count} DLL(s) for {target} to {OutputFolder} " +
                      $"and registered them in the {GroupName} Addressables group. Build Addressables content next.");
        }
    }
}
