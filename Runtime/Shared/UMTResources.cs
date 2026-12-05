using System;
using UnityEngine;

namespace UMT
{
    /// <summary>
    /// <see cref="ScriptableObject"/> holding serialized <see cref="TextAsset"/> references to the resources used by PMX import: rename lists and humanoid avatar mappings (the romanization dictionaries are removed in the Virtual Vessel Studio fork).
    /// </summary>
    public sealed class UMTResources : ScriptableObject
    {
        [SerializeField] private TextAsset m_PMXRenameListsJson;
        [SerializeField] private TextAsset m_PMXHumanoidAvatarMappingsJson;
        [SerializeField] private ComputeShader m_SDEFComputeShader;

        /// <summary>
        /// Gets the JSON <see cref="TextAsset"/> holding the PMX rename lists.
        /// </summary>
        public TextAsset pmxRenameListsJson => m_PMXRenameListsJson;

        /// <summary>
        /// Gets the JSON <see cref="TextAsset"/> holding the PMX humanoid avatar mappings.
        /// </summary>
        public TextAsset pmxHumanoidAvatarMappingsJson => m_PMXHumanoidAvatarMappingsJson;

        /// <summary>
        /// Gets the SDEF skinning <see cref="ComputeShader"/>, or null when GPU SDEF skinning is unavailable.
        /// </summary>
        public ComputeShader sdefComputeShader => m_SDEFComputeShader;

        /// <summary>
        /// Returns the PMX rename lists JSON text.
        /// </summary>
        /// <returns>The rename lists JSON content.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the rename lists asset is missing.</exception>
        public string GetPMXRenameListsJson()
        {
            return GetRequiredText(m_PMXRenameListsJson, nameof(m_PMXRenameListsJson));
        }

        /// <summary>
        /// Returns the PMX humanoid avatar mappings JSON text.
        /// </summary>
        /// <returns>The avatar mappings JSON content.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the avatar mappings asset is missing.</exception>
        public string GetPMXHumanoidAvatarMappingsJson()
        {
            return GetRequiredText(m_PMXHumanoidAvatarMappingsJson, nameof(m_PMXHumanoidAvatarMappingsJson));
        }

        private static string GetRequiredText(TextAsset asset, string fieldName)
        {
            if (asset == null)
            {
                throw new InvalidOperationException($"{nameof(UMTResources)} is missing {fieldName}.");
            }

            return asset.text;
        }

    }

}
