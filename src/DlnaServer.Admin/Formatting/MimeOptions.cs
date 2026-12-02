using DlnaServer.Core.Dlna;

namespace DlnaServer.Admin.Formatting
{
    /// <summary>
    /// The file-type dropdowns' options, as the value and label each <c>option</c> renders.
    /// </summary>
    /// <remarks>
    /// Built once. Rendered from the enum, every option boxed its value to turn it into the attribute
    /// text and looked its label up again, on every render - about 140 types per row, fourteen rows on the
    /// Settings page's file-type map. The value is the member's name, which is what <c>@bind</c> on a
    /// <c>select</c> of <see cref="DlnaMime"/> parses back, so the markup and the binding are unchanged.
    /// </remarks>
    internal static class MimeOptions
    {
        /// <summary>
        /// Every type except <see cref="DlnaMime.Undefined"/>, by MIME string - the file-type map's list,
        /// which offers <c>Undefined</c> separately as its "choose a type" placeholder.
        /// </summary>
        internal static readonly (string Value, string Label)[] Selectable =
            [.. Enum.GetValues<DlnaMime>()
                .Where(static m => m != DlnaMime.Undefined)
                .OrderBy(static m => m.ToMimeString(), StringComparer.Ordinal)
                .Select(static m => (m.ToString(), m.ToMimeString()))];

        /// <summary>
        /// The types a file can be served as, in <see cref="DlnaMimeCatalog.Servable"/>'s order.
        /// </summary>
        internal static readonly (string Value, string Label)[] Servable =
            [.. DlnaMimeCatalog.Servable.Select(static info => (info.Mime.ToString(), info.Mime.ToMimeString()))];
    }
}
