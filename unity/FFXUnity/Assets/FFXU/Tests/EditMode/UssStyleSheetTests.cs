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
    /// <summary>
    /// Lane B259: every FFXU USS stylesheet imports through Unity's USS validator with zero errors or warnings.
    /// Unity has no public API for this: the test drives the editor's internal <c>StyleSheetImporterImpl</c> by
    /// reflection (EditMode only; about 0.2 s for all sheets). If a Unity update renames or reshapes it, the test fails
    /// with a message naming the missing member; the canary below fails if the importer stops reporting warnings.
    /// </summary>
    public sealed class UssStyleSheetTests
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void AllFfxuStyleSheetsImportWithoutErrorsOrWarnings()
        {
            string ffxuRoot = Path.Combine(Application.dataPath, "FFXU");
            string[] files = Directory.GetFiles(ffxuRoot, "*.uss", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            Assert.That(files.Length, Is.GreaterThanOrEqualTo(15), "expected FFXU .uss stylesheets under Assets/FFXU");

            var diagnostics = new List<string>();
            foreach (string fullPath in files)
            {
                string relPath = "Assets" + fullPath.Substring(Application.dataPath.Length).Replace('\\', '/');
                foreach (string text in Import(relPath, File.ReadAllText(fullPath)))
                    diagnostics.Add(text.Contains(relPath) ? text : $"{relPath}: {text}");
            }

            Assert.That(diagnostics, Is.Empty,
                "USS import errors/warnings across " + files.Length + " files:\n" + string.Join("\n", diagnostics));
        }

        /// <summary>Review B259: the importer must still report a value USS doesn't support, or the test above proves
        /// nothing (a Unity update could leave <c>importErrors</c> empty or change what it holds).</summary>
        [Test]
        public void ImporterStillReportsAnUnsupportedValue()
        {
            var diagnostics = Import("Assets/canary.uss", ".canary { flex-direction: row; align-items: baseline; }");
            Assert.That(diagnostics, Has.Some.Contains("baseline"),
                "Unity's USS importer no longer reports 'align-items: baseline'; update UssStyleSheetTests.Import");
        }

        private static List<string> Import(string assetPath, string contents)
        {
            Type importerType = typeof(Editor).Assembly.GetType("UnityEditor.UIElements.StyleSheets.StyleSheetImporterImpl");
            Assert.That(importerType, Is.Not.Null, "UnityEditor StyleSheetImporterImpl should be available");
            MethodInfo importMethod = importerType.GetMethod("Import", Any, null,
                new Type[] { typeof(StyleSheet), typeof(string) }, null);
            Assert.That(importMethod, Is.Not.Null, "StyleSheetImporterImpl.Import(StyleSheet, string) should exist");
            PropertyInfo errorsProp = importerType.GetProperty("importErrors", Any);
            Assert.That(errorsProp, Is.Not.Null, "StyleSheetImporterImpl.importErrors should exist");

            object importer = Activator.CreateInstance(importerType, nonPublic: true);
            object importErrors = errorsProp.GetValue(importer);
            Assert.That(importErrors, Is.InstanceOf<IEnumerable>(), "StyleSheetImporterImpl.importErrors should be a list");
            PropertyInfo assetPathProp = importErrors.GetType().GetProperty("assetPath", Any);
            if (assetPathProp != null && assetPathProp.CanWrite) assetPathProp.SetValue(importErrors, assetPath);

            var diagnostics = new List<string>();
            StyleSheet sheet = ScriptableObject.CreateInstance<StyleSheet>();
            try
            {
                importMethod.Invoke(importer, new object[] { sheet, contents });
                foreach (object item in (IEnumerable)importErrors)
                {
                    string text = item?.ToString();
                    if (!string.IsNullOrEmpty(text)) diagnostics.Add(text);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
            return diagnostics;
        }
    }
}
