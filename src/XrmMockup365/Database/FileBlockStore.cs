using Microsoft.Xrm.Sdk;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace DG.Tools.XrmMockup.Database
{
    internal sealed class FileUploadSession
    {
        public Guid FileAttachmentId { get; set; }
        public string FileName { get; set; }
        public string MimeType { get; set; }
        public EntityReference Target { get; set; }
        public string FileAttributeName { get; set; }
        public List<FileBlock> Blocks { get; set; } = new List<FileBlock>();
        public DateTime CreatedOn { get; set; }

        // Blocks are never changed once uploaded, so a copy of the list is enough.
        public FileUploadSession Copy()
        {
            return new FileUploadSession
            {
                FileAttachmentId = FileAttachmentId,
                FileName = FileName,
                MimeType = MimeType,
                Target = Target,
                FileAttributeName = FileAttributeName,
                Blocks = new List<FileBlock>(Blocks),
                CreatedOn = CreatedOn
            };
        }
    }

    internal sealed class FileBlock
    {
        public string BlockId { get; set; }
        public byte[] Data { get; set; }
    }

    internal sealed class CommittedFile
    {
        public Guid FileAttachmentId { get; set; }
        public string FileName { get; set; }
        public string MimeType { get; set; }
        public long FileSize { get; set; }
        public byte[] Data { get; set; }
        public EntityReference Target { get; set; }
        public string FileAttributeName { get; set; }
    }

    /// <summary>
    /// The files and transfers of a <see cref="FileBlockStore"/> at one moment, to put back when a request that
    /// is undone as a whole fails. Committed files are never changed, so they are not copied.
    /// </summary>
    internal sealed class FileBlockStoreState
    {
        public Dictionary<string, FileUploadSession> PendingUploads { get; set; }
        public Dictionary<Guid, CommittedFile> CommittedFiles { get; set; }
        public Dictionary<string, CommittedFile> DownloadSessions { get; set; }
    }

    internal sealed class FileBlockStore
    {
        private readonly ConcurrentDictionary<string, FileUploadSession> pendingUploads = new ConcurrentDictionary<string, FileUploadSession>();
        private readonly ConcurrentDictionary<Guid, CommittedFile> committedFiles = new ConcurrentDictionary<Guid, CommittedFile>();
        private readonly ConcurrentDictionary<string, CommittedFile> downloadSessions = new ConcurrentDictionary<string, CommittedFile>();

        public void StartUpload(string token, FileUploadSession session)
        {
            pendingUploads[token] = session;
        }

        public FileUploadSession GetUploadSession(string token)
        {
            pendingUploads.TryGetValue(token, out var session);
            return session;
        }

        public void CommitUpload(string token, CommittedFile committedFile)
        {
            committedFiles[committedFile.FileAttachmentId] = committedFile;
            pendingUploads.TryRemove(token, out _);
        }

        public CommittedFile GetCommittedFile(Guid fileAttachmentId)
        {
            committedFiles.TryGetValue(fileAttachmentId, out var file);
            return file;
        }

        public CommittedFile RemoveCommittedFile(Guid fileAttachmentId)
        {
            committedFiles.TryRemove(fileAttachmentId, out var file);
            return file;
        }

        public void StartDownload(string token, CommittedFile committedFile)
        {
            downloadSessions[token] = committedFile;
        }

        public CommittedFile GetDownloadSession(string token)
        {
            downloadSessions.TryGetValue(token, out var file);
            return file;
        }

        public CommittedFile FindCommittedFile(EntityReference target, string fileAttributeName)
        {
            foreach (var file in committedFiles.Values)
            {
                if (file.Target?.Id == target.Id &&
                    file.Target?.LogicalName == target.LogicalName &&
                    file.FileAttributeName == fileAttributeName)
                {
                    return file;
                }
            }
            return null;
        }

        public void Clear()
        {
            pendingUploads.Clear();
            committedFiles.Clear();
            downloadSessions.Clear();
        }

        public FileBlockStoreState Capture()
        {
            var state = new FileBlockStoreState
            {
                PendingUploads = new Dictionary<string, FileUploadSession>(),
                CommittedFiles = new Dictionary<Guid, CommittedFile>(),
                DownloadSessions = new Dictionary<string, CommittedFile>()
            };
            foreach (var upload in pendingUploads) state.PendingUploads[upload.Key] = upload.Value.Copy();
            foreach (var file in committedFiles) state.CommittedFiles[file.Key] = file.Value;
            foreach (var download in downloadSessions) state.DownloadSessions[download.Key] = download.Value;
            return state;
        }

        public void Restore(FileBlockStoreState state)
        {
            Clear();
            foreach (var upload in state.PendingUploads) pendingUploads[upload.Key] = upload.Value;
            foreach (var file in state.CommittedFiles) committedFiles[file.Key] = file.Value;
            foreach (var download in state.DownloadSessions) downloadSessions[download.Key] = download.Value;
        }
    }
}
