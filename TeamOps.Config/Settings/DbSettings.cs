// Project: TeamOps.Config
// File: DbSettings.cs
using System;
using System.Configuration;
using Microsoft.Data.Sqlite;

namespace TeamOps.Config
{
    public sealed class DbSettings
    {
        public bool PortableMode { get; }
        public string DatabasePath { get; }
        public string ConnectionString { get; }

        public const string DatabasePathKey = "DatabasePath";
        public bool RequiresExistingDatabase { get; }

        public static DbSettings FromApplicationConfiguration()
        {
            var path = ConfigurationManager.AppSettings[DatabasePathKey];
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("DatabasePath nao esta configurado no app.config.");

            return new DbSettings(path, portableMode: false, requiresExistingDatabase: true);
        }

        public DbSettings(bool portableMode = false)
            : this(AppPaths.GetDatabasePath(portableMode), portableMode)
        {
        }

        public DbSettings(string databasePath, bool portableMode = false)
            : this(databasePath, portableMode, requiresExistingDatabase: false)
        {
        }

        private DbSettings(string databasePath, bool portableMode, bool requiresExistingDatabase)
        {
            if (string.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("O caminho do banco deve ser informado.", nameof(databasePath));

            PortableMode = portableMode;
            RequiresExistingDatabase = requiresExistingDatabase;
            DatabasePath = ResolveDatabasePath(databasePath);

            ConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = requiresExistingDatabase ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate,
                Pooling = true,
                DefaultTimeout = 30
            }.ToString();
        }

        internal static string ResolveDatabasePath(string path) =>
            StoragePathResolver.Resolve(path, AppContext.BaseDirectory, AppContext.BaseDirectory);

        public override string ToString() => $"DB: {DatabasePath} | Portable: {PortableMode}";
    }
}
