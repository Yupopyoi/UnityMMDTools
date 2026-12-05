using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;

namespace UMT
{
    /// <summary>
    /// Ordered PMX2FBX-style token replacement lists for general names and morph names.
    /// </summary>
    [Serializable]
    public sealed class PMXRenameLists
    {
        /// <summary>Ordered replacements applied to material, bone, rigid body, and joint names.</summary>
        public List<PMXRenameEntry> renameList = new List<PMXRenameEntry>();
        /// <summary>Ordered replacements applied to morph names.</summary>
        public List<PMXRenameEntry> morphRenameList = new List<PMXRenameEntry>();
    }

    /// <summary>
    /// A single ordered token replacement mapping a source substring to its replacement.
    /// </summary>
    [Serializable]
    public sealed class PMXRenameEntry
    {
        /// <summary>Substring to search for.</summary>
        public string from = "";
        /// <summary>Replacement text.</summary>
        public string to = "";
    }

    /// <summary>
    /// Result of a rename pass, recording how many names changed and a full original-to-renamed string map.
    /// </summary>
    public sealed class PMXRenameResult
    {
        /// <summary>Number of Japanese (local) names that changed.</summary>
        public int localNameRenameCount;
        /// <summary>Number of English names that changed.</summary>
        public int englishNameRenameCount;
        /// <summary>Per-name record of original and renamed values.</summary>
        public List<PMXStringMapEntry> stringMap = new List<PMXStringMapEntry>();

        /// <summary>
        /// Total number of names that changed across local and English names.
        /// </summary>
        public int totalRenameCount => localNameRenameCount + englishNameRenameCount;
    }

    /// <summary>
    /// A single original-to-renamed mapping entry within a rename result.
    /// </summary>
    [Serializable]
    public sealed class PMXStringMapEntry
    {
        /// <summary>Category of the renamed element (for example "material", "bone", or "morph").</summary>
        public string category = "";
        /// <summary>Index of the element within its category.</summary>
        public int index;
        /// <summary>Renamed field name (for example "name").</summary>
        public string field = "";
        /// <summary>Original name before renaming.</summary>
        public string original = "";
        /// <summary>Resulting name after renaming.</summary>
        public string renamed = "";
    }

    /// <summary>
    /// Applies ordered PMX2FBX-style token replacements to produce safe, unique PMX material, bone, morph, rigid body, and joint names.
    /// Names the lists do not cover keep their own letters, Japanese included (Virtual Vessel Studio fork: the Japanese and
    /// Chinese romanization and its 51 MB of dictionaries are removed).
    /// </summary>
    public static class PMXRenameUtilities
    {

        /// <summary>
        /// Loads the default rename lists from the rename-list JSON stored in the given resources.
        /// </summary>
        /// <param name="umtResources">UMT resources providing the rename-list JSON.</param>
        /// <returns>The deserialized rename lists.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="umtResources"/> is null.</exception>
        public static PMXRenameLists LoadRenameLists(UMTResources umtResources)
        {
            if (umtResources == null)
            {
                throw new ArgumentNullException(nameof(umtResources));
            }

            return LoadRenameListsJson(umtResources.GetPMXRenameListsJson());
        }

        /// <summary>
        /// Deserializes rename lists from a JSON string.
        /// </summary>
        /// <param name="json">Rename-list JSON.</param>
        /// <returns>The deserialized rename lists, or an empty instance when the JSON deserializes to null.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="json"/> is null or empty.</exception>
        public static PMXRenameLists LoadRenameListsJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                throw new ArgumentException("Rename list JSON is required.", nameof(json));
            }

            return JsonConvert.DeserializeObject<PMXRenameLists>(json) ?? new PMXRenameLists();
        }

        /// <summary>
        /// Asynchronously deserializes rename lists from a JSON string.
        /// </summary>
        /// <remarks>
        /// The parse itself is a single indivisible call; this yields once through <paramref name="frameBudget"/> before it so the UI can repaint, and runs on the main thread (no worker offload) to stay safe on WebGL.
        /// </remarks>
        /// <param name="frameBudget">Frame budget used to yield back to the main thread before parsing; may be null to run without yielding.</param>
        /// <param name="json">Rename-list JSON.</param>
        /// <returns>The deserialized rename lists, or an empty instance when the JSON deserializes to null.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="json"/> is null or empty.</exception>
        public static async Task<PMXRenameLists> LoadRenameListsJsonAsync(UMTFrameBudget frameBudget, string json)
        {
            await YieldIfNeeded(frameBudget);
            return LoadRenameListsJson(json);
        }

        /// <summary>
        /// Renames the material, bone, morph, rigid body, and joint names of a model in place, applying
        /// ordered token replacements, safe-name normalization, and bone-name uniqueness.
        /// </summary>
        /// <param name="model">Model whose names are renamed in place.</param>
        /// <param name="renameLists">Ordered token replacement lists to apply.</param>
        /// <param name="umtResources">Not used since the romanization was removed; kept so callers stay as they are.</param>
        /// <returns>The rename result with change counts and a string map.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> or <paramref name="renameLists"/> is null.</exception>
        public static PMXRenameResult Rename(PMXModel model, PMXRenameLists renameLists, UMTResources umtResources)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }
            if (renameLists == null)
            {
                throw new ArgumentNullException(nameof(renameLists));
            }

            string[] materialNames = BuildRenamedNames(GetOriginalNames(model.materials), renameLists.renameList, umtResources, true);
            string[] boneNames = BuildRenamedNames(GetOriginalNames(model.bones), renameLists.renameList, umtResources, false);
            string[] morphNames = BuildRenamedNames(GetOriginalNames(model.morphs), renameLists.morphRenameList, umtResources, true);
            string[] rigidBodyNames = BuildRenamedNames(GetOriginalNames(model.rigidBodies), renameLists.renameList, umtResources, false);
            string[] jointNames = BuildRenamedNames(GetOriginalNames(model.joints), renameLists.renameList, umtResources, false);
            boneNames = BuildUniqueBoneNames(model, boneNames);

            PMXRenameResult result = new PMXRenameResult();
            for (int i = 0; i < model.materials.Length; ++i)
            {
                PMXMaterial material = model.materials[i];
                string originalName = material.originalName.ToString();
                ApplyRenamedName("material", i, originalName, materialNames[i], ref material.renamedName, result);
                model.materials[i] = material;
            }

            for (int i = 0; i < model.bones.Length; ++i)
            {
                PMXBone bone = model.bones[i];
                string originalName = bone.originalName.ToString();
                ApplyRenamedName("bone", i, originalName, boneNames[i], ref bone.renamedName, result);
                model.bones[i] = bone;
            }

            for (int i = 0; i < model.morphs.Length; ++i)
            {
                PMXMorph morph = model.morphs[i];
                string originalName = morph.originalName.ToString();
                ApplyRenamedName("morph", i, originalName, morphNames[i], ref morph.renamedName, result);
                model.morphs[i] = morph;
            }

            for (int i = 0; i < model.rigidBodies.Length; ++i)
            {
                PMXRigidBody rigidBody = model.rigidBodies[i];
                string originalName = rigidBody.originalName.ToString();
                ApplyRenamedName("rigidBody", i, originalName, rigidBodyNames[i], ref rigidBody.renamedName, result);
                model.rigidBodies[i] = rigidBody;
            }

            for (int i = 0; i < model.joints.Length; ++i)
            {
                PMXJoint joint = model.joints[i];
                string originalName = joint.originalName.ToString();
                ApplyRenamedName("joint", i, originalName, jointNames[i], ref joint.renamedName, result);
                model.joints[i] = joint;
            }

            return result;
        }

        /// <summary>
        /// Asynchronously renames the material, bone, morph, rigid body, and joint names of a model in place, applying
        /// ordered token replacements, safe-name normalization, and bone-name uniqueness.
        /// </summary>
        /// <remarks>
        /// Runs entirely on the calling (main) thread and yields cooperatively through <paramref name="frameBudget"/> rather than offloading to a worker thread, so it stays responsive  and functional  on single-threaded platforms such as WebGL.
        /// </remarks>
        /// <param name="frameBudget">Frame budget used to yield back to the main thread between stages; may be null to run without yielding.</param>
        /// <param name="model">Model whose names are renamed in place.</param>
        /// <param name="renameLists">Ordered token replacement lists to apply.</param>
        /// <param name="umtResources">Not used since the romanization was removed; kept so callers stay as they are.</param>
        /// <returns>The rename result with change counts and a string map.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> or <paramref name="renameLists"/> is null.</exception>
        public static async Task<PMXRenameResult> RenameAsync(UMTFrameBudget frameBudget, PMXModel model, PMXRenameLists renameLists, UMTResources umtResources)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }
            if (renameLists == null)
            {
                throw new ArgumentNullException(nameof(renameLists));
            }

            string[] materialNames = BuildRenamedNames(GetOriginalNames(model.materials), renameLists.renameList, umtResources, true);
            await YieldIfNeeded(frameBudget);
            string[] boneNames = BuildRenamedNames(GetOriginalNames(model.bones), renameLists.renameList, umtResources, false);
            await YieldIfNeeded(frameBudget);
            string[] morphNames = BuildRenamedNames(GetOriginalNames(model.morphs), renameLists.morphRenameList, umtResources, true);
            await YieldIfNeeded(frameBudget);
            string[] rigidBodyNames = BuildRenamedNames(GetOriginalNames(model.rigidBodies), renameLists.renameList, umtResources, false);
            await YieldIfNeeded(frameBudget);
            string[] jointNames = BuildRenamedNames(GetOriginalNames(model.joints), renameLists.renameList, umtResources, false);
            await YieldIfNeeded(frameBudget);
            boneNames = BuildUniqueBoneNames(model, boneNames);
            await YieldIfNeeded(frameBudget);

            PMXRenameResult result = new PMXRenameResult();
            for (int i = 0; i < model.materials.Length; ++i)
            {
                PMXMaterial material = model.materials[i];
                string originalName = material.originalName.ToString();
                ApplyRenamedName("material", i, originalName, materialNames[i], ref material.renamedName, result);
                model.materials[i] = material;
            }
            await YieldIfNeeded(frameBudget);

            for (int i = 0; i < model.bones.Length; ++i)
            {
                PMXBone bone = model.bones[i];
                string originalName = bone.originalName.ToString();
                ApplyRenamedName("bone", i, originalName, boneNames[i], ref bone.renamedName, result);
                model.bones[i] = bone;
            }
            await YieldIfNeeded(frameBudget);

            for (int i = 0; i < model.morphs.Length; ++i)
            {
                PMXMorph morph = model.morphs[i];
                string originalName = morph.originalName.ToString();
                ApplyRenamedName("morph", i, originalName, morphNames[i], ref morph.renamedName, result);
                model.morphs[i] = morph;
            }
            await YieldIfNeeded(frameBudget);

            for (int i = 0; i < model.rigidBodies.Length; ++i)
            {
                PMXRigidBody rigidBody = model.rigidBodies[i];
                string originalName = rigidBody.originalName.ToString();
                ApplyRenamedName("rigidBody", i, originalName, rigidBodyNames[i], ref rigidBody.renamedName, result);
                model.rigidBodies[i] = rigidBody;
            }
            await YieldIfNeeded(frameBudget);

            for (int i = 0; i < model.joints.Length; ++i)
            {
                PMXJoint joint = model.joints[i];
                string originalName = joint.originalName.ToString();
                ApplyRenamedName("joint", i, originalName, jointNames[i], ref joint.renamedName, result);
                model.joints[i] = joint;
            }

            return result;
        }

        private static async Task YieldIfNeeded(UMTFrameBudget frameBudget)
        {
            if (frameBudget != null)
            {
                await frameBudget.YieldIfNeeded();
            }
        }

        private static string[] BuildRenamedNames(IReadOnlyList<string> names, IReadOnlyList<PMXRenameEntry> renameList, UMTResources umtResources, bool enforceUniqueNames)
        {
            if (names == null)
            {
                throw new ArgumentNullException(nameof(names));
            }
            if (renameList == null)
            {
                throw new ArgumentNullException(nameof(renameList));
            }

            string[] result = new string[names.Count];
            for (int i = 0; i < names.Count; ++i)
            {
                string name = names[i];
                if (string.IsNullOrEmpty(name))
                {
                    result[i] = name;
                    continue;
                }

                result[i] = ApplyOrderedReplacements(name, renameList);
            }

            HashSet<string> uniqueNames = enforceUniqueNames ? new HashSet<string>(StringComparer.Ordinal) : null;

            for (int i = 0; i < names.Count; ++i)
            {
                string renamed = result[i];
                if (string.IsNullOrEmpty(renamed))
                {
                    continue;
                }

                renamed = ToSafeName(renamed);
                if (enforceUniqueNames)
                {
                    while (uniqueNames.Contains(renamed))
                    {
                        renamed += "_";
                    }

                    uniqueNames.Add(renamed);
                }

                result[i] = renamed;
            }

            return result;
        }

        private static string[] BuildUniqueBoneNames(PMXModel model, IReadOnlyList<string> names)
        {
            int boneCount = model.bones.Length;
            int[] depths = new int[boneCount];
            byte[] states = new byte[boneCount];
            for (int i = 0; i < boneCount; ++i)
            {
                ResolveBoneDepth(model, i, depths, states);
            }

            List<int> indices = new List<int>(boneCount);
            for (int i = 0; i < boneCount; ++i)
            {
                indices.Add(i);
            }
            indices.Sort((left, right) =>
            {
                int depthComparison = depths[left].CompareTo(depths[right]);
                return depthComparison != 0 ? depthComparison : left.CompareTo(right);
            });

            string[] result = new string[boneCount];
            string[] paths = new string[boneCount];
            HashSet<string> usedPaths = new HashSet<string>(StringComparer.Ordinal);
            for (int orderIndex = 0; orderIndex < indices.Count; ++orderIndex)
            {
                int boneIndex = indices[orderIndex];
                int parentBoneIndex = model.bones[boneIndex].parentBoneIndex;
                string parentPath = parentBoneIndex >= 0 && parentBoneIndex < boneCount ? paths[parentBoneIndex] : string.Empty;
                string baseName = names[boneIndex];
                string generatedName = string.IsNullOrEmpty(baseName) ? $"Bone_{boneIndex}" : baseName;
                string path = BuildDAGPath(parentPath, generatedName);

                if (!string.IsNullOrEmpty(baseName))
                {
                    generatedName = PMXUtilities.GetUniqueName(baseName, candidate => usedPaths.Contains(BuildDAGPath(parentPath, candidate)));
                    path = BuildDAGPath(parentPath, generatedName);
                    result[boneIndex] = generatedName;
                }
                else
                {
                    if (usedPaths.Contains(path))
                    {
                        Debug.LogError($"PMX bone {boneIndex} has an empty name whose generated DAG path '{path}' conflicts with another bone.");
                    }

                    result[boneIndex] = baseName;
                }

                paths[boneIndex] = path;
                usedPaths.Add(path);
            }

            return result;
        }

        private static int ResolveBoneDepth(PMXModel model, int boneIndex, int[] depths, byte[] states)
        {
            if (states[boneIndex] == 2)
            {
                return depths[boneIndex];
            }
            if (states[boneIndex] == 1)
            {
                throw new InvalidOperationException($"PMX bone hierarchy contains a cycle involving bone index {boneIndex}.");
            }

            states[boneIndex] = 1;
            int parentBoneIndex = model.bones[boneIndex].parentBoneIndex;
            depths[boneIndex] = parentBoneIndex >= 0 && parentBoneIndex < model.bones.Length ? ResolveBoneDepth(model, parentBoneIndex, depths, states) + 1 : 0;
            states[boneIndex] = 2;
            return depths[boneIndex];
        }

        private static string BuildDAGPath(string parentPath, string name)
        {
            return string.IsNullOrEmpty(parentPath) ? name : $"{parentPath}|{name}";
        }

        private static string[] GetOriginalNames(IReadOnlyList<PMXMaterial> values)
        {
            string[] names = new string[values.Count];
            for (int i = 0; i < values.Count; ++i)
            {
                names[i] = values[i].originalName.ToString();
            }
            return names;
        }

        private static string[] GetOriginalNames(IReadOnlyList<PMXBone> values)
        {
            string[] names = new string[values.Count];
            for (int i = 0; i < values.Count; ++i)
            {
                names[i] = values[i].originalName.ToString();
            }
            return names;
        }

        private static string[] GetOriginalNames(IReadOnlyList<PMXMorph> values)
        {
            string[] names = new string[values.Count];
            for (int i = 0; i < values.Count; ++i)
            {
                names[i] = values[i].originalName.ToString();
            }
            return names;
        }

        private static string[] GetOriginalNames(IReadOnlyList<PMXRigidBody> values)
        {
            string[] names = new string[values.Count];
            for (int i = 0; i < values.Count; ++i)
            {
                names[i] = values[i].originalName.ToString();
            }
            return names;
        }

        private static string[] GetOriginalNames(IReadOnlyList<PMXJoint> values)
        {
            string[] names = new string[values.Count];
            for (int i = 0; i < values.Count; ++i)
            {
                names[i] = values[i].originalName.ToString();
            }
            return names;
        }

        private static string ApplyOrderedReplacements(string name, IReadOnlyList<PMXRenameEntry> renameList)
        {
            string renamed = name;
            foreach (PMXRenameEntry entry in renameList)
            {
                if (entry == null || string.IsNullOrEmpty(entry.from))
                {
                    continue;
                }

                if (renamed.IndexOf(entry.from, StringComparison.Ordinal) >= 0)
                {
                    renamed = renamed.Replace(entry.from, entry.to ?? string.Empty);
                }
            }

            return renamed;
        }

        /// <summary>
        /// Serializes a rename result's string map to indented JSON.
        /// </summary>
        /// <param name="result">Rename result whose string map is serialized.</param>
        /// <returns>The indented JSON representation of the string map.</returns>
        public static string ToStringMapJson(PMXRenameResult result)
        {
            return JsonConvert.SerializeObject(result.stringMap, Formatting.Indented);
        }

        private static void ApplyRenamedName(string category, int index, string original, string renamedName, ref FixedString128Bytes targetNameField, PMXRenameResult result)
        {
            AddStringMapEntry(result, category, index, "name", original, renamedName);

            if (renamedName != targetNameField.ToString())
            {
                ++result.localNameRenameCount;
                targetNameField.CopyFromTruncated(renamedName ?? string.Empty);
            }
        }

        private static void AddStringMapEntry(PMXRenameResult result, string category, int index, string field, string original, string renamed)
        {
            if (original == renamed)
            {
                return;
            }

            result.stringMap.Add(new PMXStringMapEntry
            {
                category = category,
                index = index,
                field = field,
                original = original,
                renamed = renamed,
            });
        }

        /// <summary>
        /// Removes combining diacritic marks from a string, returning a recomposed result.
        /// </summary>
        /// <param name="text">Text to strip of diacritics.</param>
        /// <returns>The text with non-spacing marks removed, or the input unchanged when null or whitespace.</returns>
        public static string RemoveDiacritics(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            string normalizedString = text.Normalize(NormalizationForm.FormD);
            StringBuilder stringBuilder = new StringBuilder();

            foreach (char c in normalizedString)
            {

                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    stringBuilder.Append(c);
                }
            }

            return stringBuilder.ToString().Normalize(NormalizationForm.FormC);
        }

        private static IEnumerable<int> EnumerateCodePoints(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                yield break;
            }

            for (int i = 0; i < value.Length; ++i)
            {
                char c = value[i];
                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    yield return char.ConvertToUtf32(c, value[++i]);
                }
                else
                {
                    yield return c;
                }
            }
        }

        // Virtual Vessel Studio fork: letters and digits of any script stay, so names keep the author's Japanese;
        // other characters still become '_' as before, keeping '/' and '.' out of bone paths.
        private static string ToSafeName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            StringBuilder builder = new StringBuilder(value.Length + 1);
            for (int i = 0; i < value.Length; ++i)
            {
                char c = value[i];
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    builder.Append(c);
                }
                else if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLetterOrDigit(value, i))
                {
                    builder.Append(c).Append(value[i + 1]);
                    ++i;
                }
                else
                {
                    builder.Append('_');
                    if (char.IsHighSurrogate(c) &&
                        i + 1 < value.Length &&
                        char.IsLowSurrogate(value[i + 1]))
                    {
                        ++i;
                    }
                }
            }

            if (builder.Length > 0 && builder[0] >= '0' && builder[0] <= '9')
            {
                builder.Insert(0, '_');
            }

            return builder.ToString();
        }

    }
}
