using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Security;
using FindJobHelper.Core;

namespace FindJobHelper.Generation;

public static class ExperienceDatabaseProviderLoader
{
    public static LoadedExperienceDatabaseProvider Load(string path)
    {
        string fullPath;
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            fullPath = Path.GetFullPath(path: path, basePath: Environment.CurrentDirectory);
        }
        catch (Exception ex) when (
            ex is ArgumentException
                or IOException
                or NotSupportedException
                or SecurityException
                or UnauthorizedAccessException)
        {
            throw ExperienceDatabaseProviderLoadException.InvalidPath(
                dllPath: path,
                innerException: ex);
        }

        if (!string.Equals(
                Path.GetExtension(fullPath),
                ".dll",
                StringComparison.OrdinalIgnoreCase))
        {
            throw ExperienceDatabaseProviderLoadException.WrongExtension(fullPath);
        }

        if (!File.Exists(fullPath))
        {
            throw ExperienceDatabaseProviderLoadException.NotFound(fullPath);
        }

        ExperienceDatabaseAssemblyLoadContext? loadContext = null;
        Assembly assembly;
        try
        {
            loadContext = new(fullPath);
            assembly = loadContext.LoadFromAssemblyPath(fullPath);
        }
        catch (BadImageFormatException ex)
        {
            loadContext?.Unload();
            throw ExperienceDatabaseProviderLoadException.InvalidAssembly(
                dllPath: fullPath,
                innerException: ex);
        }
        catch (FileNotFoundException ex)
        {
            loadContext?.Unload();
            throw ExperienceDatabaseProviderLoadException.DependencyLoadFailed(
                dllPath: fullPath,
                detailMessage: ex.Message,
                innerException: ex);
        }
        catch (FileLoadException ex)
        {
            loadContext?.Unload();
            throw ExperienceDatabaseProviderLoadException.LoadFailed(
                dllPath: fullPath,
                innerException: ex);
        }
        catch (Exception ex) when (ex is NotSupportedException or SecurityException)
        {
            loadContext?.Unload();
            throw ExperienceDatabaseProviderLoadException.LoadFailed(
                dllPath: fullPath,
                innerException: ex);
        }
        catch (Exception ex)
        {
            loadContext?.Unload();
            throw ExperienceDatabaseProviderLoadException.LoadFailed(
                dllPath: fullPath,
                innerException: ex);
        }

        try
        {
            return CreateLoadedProvider(fullPath, assembly, loadContext);
        }
        catch
        {
            loadContext.Unload();
            throw;
        }
    }

    private static LoadedExperienceDatabaseProvider CreateLoadedProvider(
        string fullPath,
        Assembly assembly,
        AssemblyLoadContext loadContext)
    {
        Type[] exportedTypes;
        try
        {
            exportedTypes = assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            var dependencyException = ex.LoaderExceptions
                .FirstOrDefault(static exception =>
                    exception is FileNotFoundException or FileLoadException);
            if (dependencyException is not null)
            {
                throw ExperienceDatabaseProviderLoadException.DependencyLoadFailed(
                    dllPath: fullPath,
                    detailMessage: dependencyException.Message,
                    innerException: ex);
            }

            var loaderMessage = ex.LoaderExceptions
                .FirstOrDefault(static exception => exception is not null)?.Message;
            throw ExperienceDatabaseProviderLoadException.TypeInspectionFailed(
                dllPath: fullPath,
                detailMessage: loaderMessage,
                innerException: ex);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException)
        {
            throw ExperienceDatabaseProviderLoadException.DependencyLoadFailed(
                dllPath: fullPath,
                detailMessage: ex.Message,
                innerException: ex);
        }
        catch (Exception ex)
        {
            throw ExperienceDatabaseProviderLoadException.TypeInspectionFailed(
                dllPath: fullPath,
                detailMessage: ex.Message,
                innerException: ex);
        }

        var providerTypes = exportedTypes
            .Where(static type =>
            {
                if (type is not { IsClass: true, IsAbstract: false })
                {
                    return false;
                }

                if (!typeof(IExperienceDatabaseProvider).IsAssignableFrom(type))
                {
                    return false;
                }

                return true;
            })
            .ToArray();
        if (providerTypes.Length == 0)
        {
            throw ExperienceDatabaseProviderLoadException.NoProviderFound(fullPath);
        }

        if (providerTypes.Length > 1)
        {
            var names = providerTypes
                .Select(static type => type.FullName ?? type.Name)
                .Order()
                .ToImmutableArray();
            throw ExperienceDatabaseProviderLoadException.MultipleProvidersFound(
                dllPath: fullPath,
                providerTypeNames: names);
        }

        var providerType = providerTypes[0];
        ConstructorInfo? constructor;
        try
        {
            constructor = providerType.GetConstructor(Type.EmptyTypes);
        }
        catch (Exception ex)
        {
            throw ExperienceDatabaseProviderLoadException.ProviderInspectionFailed(
                dllPath: fullPath,
                providerTypeName: providerType.FullName,
                innerException: ex);
        }
        if (constructor is null)
        {
            throw ExperienceDatabaseProviderLoadException.MissingParameterlessConstructor(
                dllPath: fullPath,
                providerTypeName: providerType.FullName);
        }

        IExperienceDatabaseProvider provider;
        try
        {
            provider = (IExperienceDatabaseProvider) constructor.Invoke(null);
        }
        catch (Exception ex)
        {
            var cause = UnwrapInvocationException(ex);
            throw ExperienceDatabaseProviderLoadException.ProviderConstructionFailed(
                dllPath: fullPath,
                providerTypeName: providerType.FullName,
                innerException: cause);
        }

        try
        {
            var result = provider.Create();
            if (result is null)
            {
                throw ExperienceDatabaseProviderLoadException.NullProviderResult(
                    dllPath: fullPath,
                    providerTypeName: providerType.FullName);
            }

            var userSecretsId = (provider as IUserSecretsIdProvider)?.UserSecretsId;
            return new(result, assembly, loadContext, userSecretsId);
        }
        catch (ExperienceDatabaseProviderLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var cause = UnwrapInvocationException(ex);
            throw ExperienceDatabaseProviderLoadException.ProviderCreateFailed(
                dllPath: fullPath,
                providerTypeName: providerType.FullName,
                innerException: cause);
        }
    }

    private static Exception UnwrapInvocationException(Exception exception)
    {
        if (exception is TargetInvocationException { InnerException: { } inner })
        {
            return inner;
        }

        return exception;
    }
}

public sealed class LoadedExperienceDatabaseProvider : IDisposable
{
    private AssemblyLoadContext? _loadContext;

    public LoadedExperienceDatabaseProvider(
        ExperienceDatabaseProviderResult result,
        Assembly assembly)
    {
        Result = result;
        Assembly = assembly;
    }

    internal LoadedExperienceDatabaseProvider(
        ExperienceDatabaseProviderResult result,
        Assembly assembly,
        AssemblyLoadContext loadContext,
        string? userSecretsId)
        : this(result, assembly)
    {
        _loadContext = loadContext;
        UserSecretsId = userSecretsId;
    }

    public ExperienceDatabaseProviderResult Result { get; }

    public Assembly Assembly { get; }

    /// <summary>
    /// The MSBuild <c>UserSecretsId</c> reported by the provider itself via
    /// <see cref="IUserSecretsIdProvider"/>, or <see langword="null"/> when
    /// the provider does not implement it. Read per load so a rebuilt
    /// provider is picked up on the next generation without host caching.
    /// </summary>
    public string? UserSecretsId { get; }

    public void Dispose()
    {
        var loadContext = Interlocked.Exchange(location1: ref _loadContext, value: null);
        loadContext?.Unload();
    }
}

public sealed class ExperienceDatabaseProviderLoadException : Exception
{
    public ExperienceDatabaseProviderLoadException(
        string message,
        Exception? innerException = null,
        string? dllPath = null,
        string? providerTypeName = null,
        ImmutableArray<string> providerTypeNames = default)
        : base(message, innerException)
    {
        DllPath = dllPath;
        ProviderTypeName = providerTypeName;
        ProviderTypeNames = providerTypeNames.IsDefault
            ? ImmutableArray<string>.Empty
            : providerTypeNames;
    }

    public string? DllPath { get; }

    public string? ProviderTypeName { get; }

    public ImmutableArray<string> ProviderTypeNames { get; }

    internal static ExperienceDatabaseProviderLoadException InvalidPath(
        string dllPath,
        Exception innerException)
    {
        return new(
            message: "The experience database DLL path is invalid.",
            innerException: innerException,
            dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException WrongExtension(
        string dllPath)
    {
        var message = $"Experience database path must have a .dll extension: '{dllPath}'.";
        return new(message: message, dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException NotFound(
        string dllPath)
    {
        var message = $"Experience database DLL was not found: '{dllPath}'.";
        return new(message: message, dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException InvalidAssembly(
        string dllPath,
        BadImageFormatException innerException)
    {
        var message = $"Experience database DLL is not a valid .NET assembly: '{dllPath}'.";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException DependencyLoadFailed(
        string dllPath,
        string detailMessage,
        Exception innerException)
    {
        var message =
            $"A dependency required by experience database DLL '{dllPath}' could not be loaded: {detailMessage}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException LoadFailed(
        string dllPath,
        Exception innerException)
    {
        var message = $"Experience database DLL '{dllPath}' could not be loaded: {innerException.Message}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException TypeInspectionFailed(
        string dllPath,
        string? detailMessage,
        Exception innerException)
    {
        var message = detailMessage is null
            ? $"Types in experience database DLL '{dllPath}' could not be inspected."
            : $"Types in experience database DLL '{dllPath}' could not be inspected: {detailMessage}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException NoProviderFound(
        string dllPath)
    {
        var message =
            $"Experience database DLL '{dllPath}' contains no exported concrete implementation of {nameof(IExperienceDatabaseProvider)}.";
        return new(message: message, dllPath: dllPath);
    }

    internal static ExperienceDatabaseProviderLoadException MultipleProvidersFound(
        string dllPath,
        ImmutableArray<string> providerTypeNames)
    {
        var names = string.Join(", ", providerTypeNames);
        var message =
            $"Experience database DLL '{dllPath}' contains multiple provider implementations: {names}.";
        return new(
            message: message,
            dllPath: dllPath,
            providerTypeNames: providerTypeNames);
    }

    internal static ExperienceDatabaseProviderLoadException ProviderInspectionFailed(
        string dllPath,
        string? providerTypeName,
        Exception innerException)
    {
        var message =
            $"Experience database provider '{providerTypeName}' could not be inspected: {innerException.Message}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath,
            providerTypeName: providerTypeName);
    }

    internal static ExperienceDatabaseProviderLoadException MissingParameterlessConstructor(
        string dllPath,
        string? providerTypeName)
    {
        var message =
            $"Experience database provider '{providerTypeName}' must have a public parameterless constructor.";
        return new(
            message: message,
            dllPath: dllPath,
            providerTypeName: providerTypeName);
    }

    internal static ExperienceDatabaseProviderLoadException ProviderConstructionFailed(
        string dllPath,
        string? providerTypeName,
        Exception innerException)
    {
        var message =
            $"Experience database provider '{providerTypeName}' could not be constructed: {innerException.Message}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath,
            providerTypeName: providerTypeName);
    }

    internal static ExperienceDatabaseProviderLoadException NullProviderResult(
        string dllPath,
        string? providerTypeName)
    {
        var message =
            $"Experience database provider '{providerTypeName}' returned a null result.";
        return new(
            message: message,
            dllPath: dllPath,
            providerTypeName: providerTypeName);
    }

    internal static ExperienceDatabaseProviderLoadException ProviderCreateFailed(
        string dllPath,
        string? providerTypeName,
        Exception innerException)
    {
        var message =
            $"Experience database provider '{providerTypeName}' failed while creating the databases: {innerException.Message}";
        return new(
            message: message,
            innerException: innerException,
            dllPath: dllPath,
            providerTypeName: providerTypeName);
    }
}
