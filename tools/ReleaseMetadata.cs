using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

// Inspect constants/resources without loading or executing application code.
public static class HeePosReleaseMetadata
{
    public static object Constant(string path, string typeNamespace, string typeName, string fieldName)
    {
        using (var stream = File.OpenRead(path))
        using (var pe = new PEReader(stream))
        {
            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.TypeDefinitions)
            {
                var type = metadata.GetTypeDefinition(handle);
                if (metadata.GetString(type.Namespace) != typeNamespace || metadata.GetString(type.Name) != typeName) continue;
                foreach (var fieldHandle in type.GetFields())
                {
                    var field = metadata.GetFieldDefinition(fieldHandle);
                    if (metadata.GetString(field.Name) != fieldName || field.GetDefaultValue().IsNil) continue;
                    var value = metadata.GetConstant(field.GetDefaultValue());
                    var reader = metadata.GetBlobReader(value.Value);
                    if (value.TypeCode == ConstantTypeCode.Int32) return reader.ReadInt32();
                    if (value.TypeCode == ConstantTypeCode.String) return reader.ReadUTF16(reader.Length);
                    throw new InvalidDataException("Unsupported release constant: " + fieldName);
                }
            }
            throw new InvalidDataException("Release constant not found: " + typeName + "." + fieldName);
        }
    }

    public static string Resource(string path, string resourceName)
    {
        using (var stream = File.OpenRead(path))
        using (var pe = new PEReader(stream))
        {
            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.ManifestResources)
            {
                var resource = metadata.GetManifestResource(handle);
                if (metadata.GetString(resource.Name) != resourceName || !resource.Implementation.IsNil) continue;
                var block = pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress);
                var offset = checked((int)resource.Offset);
                var reader = block.GetReader(offset, block.Length - offset);
                var length = reader.ReadInt32();
                return Encoding.UTF8.GetString(reader.ReadBytes(length));
            }
            throw new InvalidDataException("Embedded release resource not found: " + resourceName);
        }
    }
}
