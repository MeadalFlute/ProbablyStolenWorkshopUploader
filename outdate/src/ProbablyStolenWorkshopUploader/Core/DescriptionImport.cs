using System;
using System.Text;

namespace ProbablyStolenWorkshopUploader.Core
{
    internal sealed class DescriptionImport
    {
        private readonly UploadMetadata target;
        private readonly string original;
        internal string Language { get; }
        internal string Value { get; }

        internal DescriptionImport(UploadMetadata target, string value)
        {
            if (value == null || Encoding.UTF8.GetByteCount(value) >= 8000)
                throw new InvalidOperationException(Text.T("远端描述无效或过长，草稿保留。", "Remote description is invalid or too long. Draft retained."));
            this.target = target;
            original = target.Description;
            Language = target.Language;
            Value = value;
        }

        internal UploadMetadata Apply(UploadMetadata current, Action<UploadMetadata> save)
        {
            if (!ReferenceEquals(current, target) || current.Language != Language || current.Description != original)
                throw new InvalidOperationException(Text.T("当前草稿已变化，请重新同步。", "The draft changed; sync again."));
            var next = current.Copy();
            next.Description = Value;
            next.RememberLanguage();
            save(next);
            return next;
        }
    }
}
