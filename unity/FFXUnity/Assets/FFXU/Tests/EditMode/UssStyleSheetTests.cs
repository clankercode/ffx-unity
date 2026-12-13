using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B259: every FFXU USS stylesheet imports through Unity's USS validator with zero errors or warnings.</summary>
    public sealed class UssStyleSheetTests
    {
        [Test]
        public void AllFfxuStyleSheetsImportWithoutErrorsOrWarnings()
        {
            Type importerType = typeof(Editor).Assembly.GetType(
                "UnityEditor.UIElements.StyleSheets.StyleSheetImporterImpl");
            Assert.That(importerType, Is.Not.Null, "UnityEditor StyleSheetImporterImpl should be available");

            MethodInfo importMethod = importerType.GetMethod(
                "Import",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new Type[] { typeof(StyleSheet), typeof(string) },
                null);
            Assert.That(importMethod, Is.Not.Null, "StyleSheetImporterImpl.Import(StyleSheet, string) should exist");

            PropertyInfo errorsProp = importerType.GetProperty(
                "importErrors",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(errorsProp, Is.Not.Null, "StyleSheetImporterImpl.importErrors should exist");

            string ffxuRoot = Path.Combine(Application.dataPath, "FFXU");
            string[] files = Directory.GetFiles(ffxuRoot, "*.uss", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(15), "expected FFXU .uss stylesheets under Assets/FFXU");

            var diagnostics = new List<string>();
            foreach (string fullPath in files)
            {
                string relPath = "Assets" + fullPath.Substring(Application.dataPath.Length).Replace('\\', '/');
                string contents = File.ReadAllText(fullPath);

                object importer = Activator.CreateInstance(importerType, nonPublic: true);
                object importErrors = errorsProp.GetValue(importer);
                PropertyInfo assetPathProp = importErrors.GetType().GetProperty(
                    "assetPath",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (assetPathProp != null && assetPathProp.CanWrite)
                    assetPathProp.SetValue(importErrors, relPath);

                StyleSheet sheet = ScriptableObject.CreateInstance<StyleSheet>();
                try
                {
                    importMethod.Invoke(importer, new object[] { sheet, contents });
                    if (importErrors is IEnumerable list)
                    {
                        foreach (object item in list)
                        {
                            if (item == null) continue;
                            string text = item.ToString();
                            if (!string.IsNullOrEmpty(text))
                                diagnostics.Add(text.Contains(relPath) ? text : $"{relPath}: {text}");
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(sheet);
                }
            }

            Assert.That(diagnostics, Is.Empty,
                "USS import errors/warnings across " + files.Length + " files:\n" + string.Join("\n", diagnostics));
        }
    }
}
