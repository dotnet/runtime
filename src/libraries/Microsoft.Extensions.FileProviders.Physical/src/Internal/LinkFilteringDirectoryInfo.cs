// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;

namespace Microsoft.Extensions.FileProviders.Physical
{
    /// <summary>
    /// A directory that hides directory links from the matcher once the allowed depth is exhausted,
    /// preventing infinite recursion when links form a cycle. Links are still followed for the
    /// finite number of pattern segments before the first recursive wildcard. File links are kept,
    /// and the root may itself be a link.
    /// </summary>
    internal sealed class LinkFilteringDirectoryInfo : DirectoryInfoBase
    {
        private readonly DirectoryInfo _directoryInfo;
        private readonly int _linkFollowDepth;
        private readonly bool _isParentPath;

        public LinkFilteringDirectoryInfo(DirectoryInfo directoryInfo, int linkFollowDepth)
            : this(directoryInfo, linkFollowDepth, isParentPath: false)
        {
        }

        private LinkFilteringDirectoryInfo(DirectoryInfo directoryInfo, int linkFollowDepth, bool isParentPath)
        {
            _directoryInfo = directoryInfo;
            _linkFollowDepth = linkFollowDepth;
            _isParentPath = isParentPath;
        }

        public override string Name => _isParentPath ? ".." : _directoryInfo.Name;

        public override string FullName => _directoryInfo.FullName;

        public override DirectoryInfoBase? ParentDirectory =>
            _directoryInfo.Parent is { } parent ? new LinkFilteringDirectoryInfo(parent, linkFollowDepth: 0) : null;

        public override IEnumerable<FileSystemInfoBase> EnumerateFileSystemInfos()
        {
            // If the directory did not exist when the DirectoryInfo was created, but does now (or vice versa),
            // we need to call Refresh(). Otherwise Exists would provide stale information.
            _directoryInfo.Refresh();

            if (!_directoryInfo.Exists)
            {
                yield break;
            }

            IEnumerable<FileSystemInfo> fileSystemInfos;
            try
            {
                fileSystemInfos = _directoryInfo.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly);
            }
            catch (DirectoryNotFoundException)
            {
                yield break;
            }

            int childLinkFollowDepth = _linkFollowDepth > 0 ? _linkFollowDepth - 1 : 0;

            foreach (FileSystemInfo fileSystemInfo in fileSystemInfos)
            {
                if (fileSystemInfo is not DirectoryInfo directoryInfo)
                {
                    yield return new FileInfoWrapper((FileInfo)fileSystemInfo);
                    continue;
                }

                if (_linkFollowDepth == 0 && FileSystemInfoHelper.IsLink(directoryInfo))
                {
                    continue;
                }

                yield return new LinkFilteringDirectoryInfo(directoryInfo, childLinkFollowDepth);
            }
        }

        public override DirectoryInfoBase GetDirectory(string path) =>
            new LinkFilteringDirectoryInfo(
                new DirectoryInfo(Path.Combine(_directoryInfo.FullName, path)),
                _linkFollowDepth > 0 ? _linkFollowDepth - 1 : 0,
                isParentPath: string.Equals(path, "..", StringComparison.Ordinal));

        public override FileInfoBase GetFile(string path) =>
            new FileInfoWrapper(new FileInfo(Path.Combine(_directoryInfo.FullName, path)));
    }
}
