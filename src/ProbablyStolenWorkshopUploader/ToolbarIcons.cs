using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProbablyStolenWorkshopUploader
{
    internal sealed class ToolbarIcons : IDisposable
    {
        private readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        internal Sprite Get(string name)
        {
            if (sprites.TryGetValue(name, out var sprite)) return sprite;
            using var stream = typeof(ToolbarIcons).Assembly.GetManifestResourceStream(
                "ProbablyStolenWorkshopUploader.Assets." + name + ".png");
            if (stream == null) throw new InvalidOperationException("Missing toolbar icon: " + name);
            var bytes = new byte[stream.Length];
            int offset = 0, read;
            while (offset < bytes.Length && (read = stream.Read(bytes, offset, bytes.Length - offset)) > 0) offset += read;
            var texture = new Texture2D(2, 2) { name = "PS uploader " + name };
            if (!ImageConversion.LoadImage(texture, bytes, true))
            { UnityEngine.Object.Destroy(texture); throw new InvalidOperationException("Invalid toolbar icon: " + name); }
            sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
            sprites.Add(name, sprite);
            return sprite;
        }
        public void Dispose()
        {
            foreach (var sprite in sprites.Values)
            {
                UnityEngine.Object.Destroy(sprite.texture);
                UnityEngine.Object.Destroy(sprite);
            }
            sprites.Clear();
        }
    }
}
