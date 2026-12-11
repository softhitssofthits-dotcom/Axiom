using Axiom.Core;
using Axiom.Runtime.Builtins;
using Axiom.Semantics;

namespace Axiom.Runtime;

public sealed partial class BytecodeVm
{
    private RuntimeValue EvaluateMakeDirBuiltin(string path, TextLocation location)
    {
        try
        {
            Directory.CreateDirectory(WriteFileSystemArgument("MAKEDIR", "path", path, location, directory: true));
            return RuntimeValue.FromBoolean(true);
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("MAKEDIR", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateDeleteDirBuiltin(string path, TextLocation location)
    {
        try
        {
            var fullPath = WriteFileSystemArgument("DELETEDIR", "path", path, location, directory: true);
            if (!Directory.Exists(fullPath))
            {
                return RuntimeValue.FromBoolean(false);
            }

            Directory.Delete(fullPath, recursive: false);
            return RuntimeValue.FromBoolean(true);
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("DELETEDIR", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateDeleteDirRecursiveBuiltin(string path, TextLocation location)
    {
        try
        {
            var fullPath = WriteFileSystemArgument("DELETEDIRRECURSIVE", "path", path, location, directory: true);
            if (!Directory.Exists(fullPath))
            {
                return RuntimeValue.FromBoolean(false);
            }

            Directory.Delete(fullPath, recursive: true);
            return RuntimeValue.FromBoolean(true);
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("DELETEDIRRECURSIVE", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateCopyDirBuiltin(string source, string destination, bool overwrite, TextLocation location)
    {
        try
        {
            var sourcePath = NormalizeFileSystemArgument("COPYDIR", "source", source, location);
            var destinationPath = WriteFileSystemArgument("COPYDIR", "destination", destination, location, directory: true);
            EnsureDirectoryExists("COPYDIR", "source", sourcePath, location);
            BuiltinFileSystemHelpers.CopyDirectory(sourcePath, destinationPath, overwrite, ThrowIfBuiltinCancellationRequested);
            return RuntimeValue.FromBoolean(true);
        }
        catch (RuntimeFailureException)
        {
            throw;
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("COPYDIR", "destination", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateMoveDirBuiltin(string source, string destination, TextLocation location)
    {
        try
        {
            var sourcePath = WriteFileSystemArgument("MOVEDIR", "source", source, location, directory: true);
            var destinationPath = WriteFileSystemArgument("MOVEDIR", "destination", destination, location, directory: true);
            EnsureDirectoryExists("MOVEDIR", "source", sourcePath, location);
            Directory.Move(sourcePath, destinationPath);
            return RuntimeValue.FromBoolean(true);
        }
        catch (RuntimeFailureException)
        {
            throw;
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("MOVEDIR", "destination", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateRenameDirBuiltin(string path, string newName, TextLocation location)
    {
        try
        {
            var sourcePath = WriteFileSystemArgument("RENAMEDIR", "path", path, location, directory: true);
            EnsureDirectoryExists("RENAMEDIR", "path", sourcePath, location);
            EnsureSimpleFileSystemName("RENAMEDIR", "newName", newName, location);

            var parent = Path.GetDirectoryName(sourcePath);
            if (string.IsNullOrEmpty(parent))
            {
                ReportBuiltInArgumentError("RENAMEDIR", "path", "не содержит родительскую папку.", location);
                throw new RuntimeFailureException();
            }

            Directory.Move(sourcePath, ResolveWritePath(Path.Combine(parent, newName), directory: true));
            return RuntimeValue.FromBoolean(true);
        }
        catch (RuntimeFailureException)
        {
            throw;
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("RENAMEDIR", "newName", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateCurrentDirBuiltin(TextLocation location)
    {
        try
        {
            return RuntimeValue.FromString(BuiltinFileSystemHelpers.NormalizeFileSystemPath(_host.CurrentDirectory));
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("CURRENTDIR", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateChangeDirBuiltin(string path, TextLocation location)
    {
        try
        {
            var fullPath = NormalizeFileSystemArgument("CHANGEDIR", "path", path, location);
            EnsureDirectoryExists("CHANGEDIR", "path", ResolveReadPath(fullPath), location);
            _host.ChangeCurrentDirectory(fullPath);
            return RuntimeValue.FromBoolean(true);
        }
        catch (RuntimeFailureException)
        {
            throw;
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("CHANGEDIR", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }

    private RuntimeValue EvaluateDirSizeBuiltin(string path, TextLocation location)
    {
        try
        {
            var fullPath = NormalizeFileSystemArgument("DIRSIZE", "path", path, location);
            EnsureDirectoryExists("DIRSIZE", "path", ResolveReadPath(fullPath), location);
            return RuntimeValue.FromLong(_host.EmbeddedResources?.GetDirectorySize(fullPath, ThrowIfBuiltinCancellationRequested) ?? BuiltinFileSystemHelpers.GetDirectorySize(fullPath, ThrowIfBuiltinCancellationRequested));
        }
        catch (RuntimeFailureException)
        {
            throw;
        }
        catch (OverflowException)
        {
            ReportNumericOverflow("Суммарный размер папки в функции DIRSIZE", TypeSymbol.Long, location);
            throw new RuntimeFailureException();
        }
        catch (Exception ex) when (BuiltinFileSystemHelpers.IsFileSystemException(ex))
        {
            ReportFileSystemFailure("DIRSIZE", "path", ex, location);
            throw new RuntimeFailureException();
        }
    }
}
