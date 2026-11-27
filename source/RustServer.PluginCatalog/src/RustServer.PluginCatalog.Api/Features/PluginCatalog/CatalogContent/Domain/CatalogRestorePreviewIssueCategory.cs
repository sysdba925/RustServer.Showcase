namespace RustServer.PluginCatalog.Api.Features.PluginCatalog.CatalogContent.Domain;

public enum CatalogRestorePreviewIssueCategory
{
    InvalidField,
    UnmappedField,
    MissingRequiredField,
    InvalidRelationship,
    MissingMedia,
    InvalidMedia,
    DuplicateIdentifier
}
