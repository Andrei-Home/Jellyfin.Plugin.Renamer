const PLUGIN_ID = 'b4d1b82f-87d2-4302-8e12-881b8bb13890';

function escapeHtml(value) {
    if (value === null || value === undefined) {
        return '';
    }
    return String(value)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

function apiFetchJson(relativePath, method, body) {
    const url = ApiClient.getUrl(relativePath);
    const options = {
        type: method || 'GET',
        url: url,
        dataType: 'json'
    };
    if (body !== undefined) {
        options.data = JSON.stringify(body);
        options.contentType = 'application/json';
    }
    return ApiClient.ajax(options);
}

function showToast(message) {
    if (window.Dashboard && typeof Dashboard.alert === 'function') {
        Dashboard.alert(message);
    }
}

export default function (view) {
    let librariesState = [];
    let lastFocusedTemplateInput = null;
    let statusPollTimer = null;
    let validationDebounceTimers = {};

    function getEl(id) {
        return view.querySelector('#' + id);
    }

    function mapHardlinkEnumToValue(rawVal) {
        if (rawVal === 'Skip' || rawVal === 1) return '1';
        if (rawVal === 'RenameInPlace' || rawVal === 2) return '2';
        return '0';
    }

    function renderLibraries() {
        const container = getEl('librariesContainer');
        if (!librariesState || librariesState.length === 0) {
            container.innerHTML = '<div class="fieldDescription">No virtual media libraries found on this Jellyfin server.</div>';
            renderCleanupLibraries();
            return;
        }

        const html = librariesState.map((lib, idx) => {
            const idStr = escapeHtml(lib.Id);
            const name = escapeHtml(lib.Name);
            const typeLabel = escapeHtml((lib.CollectionType || 'mixed').toUpperCase());
            const paths = (lib.Locations || []).map(escapeHtml).join(' | ') || 'No physical paths';
            const settings = lib.Settings || {};
            const excluded = (settings.ExcludedSubfolders || []).join(', ');

            return `
                <div class="renamer-lib-card" data-lib-index="${idx}" data-lib-id="${idStr}">
                    <div class="renamer-lib-header">
                        <label style="display:flex;align-items:center;gap:0.5rem;cursor:pointer;font-weight:600;">
                            <input type="checkbox" class="lib-enable-chk" data-lib-index="${idx}" ${lib.IsEnabled ? 'checked' : ''} />
                            <span>${name}</span>
                            <span class="renamer-badge badge-type">${typeLabel}</span>
                        </label>
                        <label style="display:flex;align-items:center;gap:0.4rem;font-size:0.86em;cursor:pointer;">
                            <input type="checkbox" class="lib-dryrun-chk" data-lib-index="${idx}" ${settings.DryRunOnly ? 'checked' : ''} />
                            <span>Dry-Run Only</span>
                        </label>
                    </div>
                    <div class="renamer-lib-paths">${paths}</div>
                    <details class="renamer-lib-overrides">
                        <summary style="cursor:pointer;font-size:0.86em;opacity:0.85;">Subfolder Exclusions &amp; Template Overrides</summary>
                        <div class="renamer-grid-2" style="margin-top:0.65rem;">
                            <div>
                                <label class="inputLabel">Excluded Subfolders (comma-separated)</label>
                                <input is="emby-input" type="text" class="lib-excluded-input" data-lib-index="${idx}"
                                       placeholder="_incoming, extras, downloads" value="${escapeHtml(excluded)}" />
                            </div>
                            <div>
                                <label class="inputLabel">Custom Folder Template Override (optional)</label>
                                <input is="emby-input" type="text" class="lib-folder-tpl-input" data-lib-index="${idx}"
                                       placeholder="Use global default" value="${escapeHtml(settings.CustomFolderTemplate || '')}" />
                            </div>
                            <div>
                                <label class="inputLabel">Custom Movie File Template (optional)</label>
                                <input is="emby-input" type="text" class="lib-movie-tpl-input" data-lib-index="${idx}"
                                       placeholder="Use global default" value="${escapeHtml(settings.CustomMovieFileTemplate || '')}" />
                            </div>
                            <div>
                                <label class="inputLabel">Custom Episode File Template (optional)</label>
                                <input is="emby-input" type="text" class="lib-episode-tpl-input" data-lib-index="${idx}"
                                       placeholder="Use global default" value="${escapeHtml(settings.CustomEpisodeFileTemplate || '')}" />
                            </div>
                        </div>
                    </details>
                </div>`;
        }).join('');

        container.innerHTML = html;
        renderCleanupLibraries();
    }

    function renderCleanupLibraries() {
        const select = getEl('selCleanupLibrary');
        if (!select) return;
        select.innerHTML = librariesState.length
            ? librariesState.map(lib =>
                `<option value="${escapeHtml(lib.Id)}">${escapeHtml(lib.Name)}</option>`).join('')
            : '<option value="">No libraries available</option>';
    }

    function syncLibraryDomIntoState() {
        view.querySelectorAll('.renamer-lib-card').forEach(card => {
            const idx = parseInt(card.getAttribute('data-lib-index'), 10);
            const lib = librariesState[idx];
            if (!lib) return;

            const enableChk = card.querySelector('.lib-enable-chk');
            const dryRunChk = card.querySelector('.lib-dryrun-chk');
            const excludedInput = card.querySelector('.lib-excluded-input');
            const folderTplInput = card.querySelector('.lib-folder-tpl-input');
            const movieTplInput = card.querySelector('.lib-movie-tpl-input');
            const episodeTplInput = card.querySelector('.lib-episode-tpl-input');

            const isEnabled = !!(enableChk && enableChk.checked);
            lib.IsEnabled = isEnabled;
            lib.Settings = {
                IsEnabled: isEnabled,
                DryRunOnly: !!(dryRunChk && dryRunChk.checked),
                ExcludedSubfolders: excludedInput && excludedInput.value
                    ? excludedInput.value.split(',').map(s => s.trim()).filter(Boolean)
                    : [],
                CustomFolderTemplate: folderTplInput && folderTplInput.value.trim() ? folderTplInput.value.trim() : null,
                CustomMovieFileTemplate: movieTplInput && movieTplInput.value.trim() ? movieTplInput.value.trim() : null,
                CustomEpisodeFileTemplate: episodeTplInput && episodeTplInput.value.trim() ? episodeTplInput.value.trim() : null
            };
        });
    }

    async function loadLibraries() {
        try {
            const libs = await apiFetchJson('Plugins/Renamer/Libraries', 'GET');
            librariesState = Array.isArray(libs) ? libs : [];
            renderLibraries();
        } catch (err) {
            getEl('librariesContainer').innerHTML =
                '<div class="fieldDescription">Unable to load libraries: ' + escapeHtml(err.message || err) + '</div>';
        }
    }

    async function validateTemplateInput(inputEl) {
        const targetId = inputEl.getAttribute('data-preview-target');
        const pill = targetId ? getEl(targetId) : null;
        if (!pill) return;

        const payload = {
            Template: inputEl.value || '',
            IsFolderTemplate: inputEl.getAttribute('data-is-folder') === 'true',
            IsEpisode: inputEl.getAttribute('data-is-episode') === 'true',
            SpaceReplacement: getEl('selSpaceReplacement').value,
            IllegalCharacterReplacement: getEl('txtIllegalCharReplacement').value || '-'
        };

        try {
            const res = await apiFetchJson('Plugins/Renamer/ValidateTemplate', 'POST', payload);
            pill.classList.remove('invalid', 'warn');
            if (!res.IsValid) {
                pill.classList.add('invalid');
                pill.textContent = 'Invalid: ' + (res.Warnings || []).join(' ');
            } else if (res.Warnings && res.Warnings.length > 0) {
                pill.classList.add('warn');
                pill.textContent = 'Preview: ' + (res.SampleOutput || '') + ' (' + res.Warnings.join(' ') + ')';
            } else {
                pill.textContent = 'Preview: ' + (res.SampleOutput || '');
            }
        } catch {
            pill.textContent = '';
        }
    }

    function scheduleAllTemplatePreviews() {
        view.querySelectorAll('[data-preview-target]').forEach(inputEl => {
            validateTemplateInput(inputEl);
        });
    }

    async function loadConfiguration() {
        Dashboard.showLoadingMsg();
        try {
            const config = await ApiClient.getPluginConfiguration(PLUGIN_ID);

            getEl('txtMovieFileTemplate').value = config.MovieFileTemplate || '{Title} ({Year}) [{Resolution}]';
            getEl('txtMovieFolderTemplate').value = config.MovieFolderTemplate || '{Title} ({Year})';
            getEl('txtEpisodeFileTemplate').value = config.EpisodeFileTemplate || '{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle} [{Resolution}]';
            getEl('txtSeriesFolderTemplate').value = config.SeriesFolderTemplate || '{SeriesName} ({Year})';
            getEl('txtSeasonFolderTemplate').value = config.SeasonFolderTemplate || 'Season {SeasonNumber:00}';
            getEl('txtSidecarExtensions').value = (config.SidecarExtensions || []).join(', ');
            getEl('selSpaceReplacement').value = config.SpaceReplacement || ' ';
            getEl('txtIllegalCharReplacement').value = config.IllegalCharacterReplacement ?? '-';

            getEl('chkEnableActivePlaybackGuard').checked = config.EnableActivePlaybackGuard !== false;
            getEl('chkRequireMetadataMatch').checked = config.RequireMetadataMatch !== false;
            getEl('chkDefaultDryRun').checked = config.DefaultDryRun !== false;
            getEl('chkEnableMovieFolderRenaming').checked = config.EnableMovieFolderRenaming !== false;
            getEl('chkEnableSeriesFolderRenaming').checked = config.EnableSeriesFolderRenaming !== false;
            getEl('chkEnableSeasonFolderRenaming').checked = config.EnableSeasonFolderRenaming !== false;
            getEl('chkEnableRealtimeRenaming').checked = !!config.EnableRealtimeRenaming;

            const debounce = config.RealtimeDebounceSeconds || 20;
            getEl('rngRealtimeDebounce').value = debounce;
            getEl('lblDebounceValue').textContent = String(debounce);

            getEl('selHardlinkAction').value = mapHardlinkEnumToValue(config.HardlinkAction);
            getEl('selJournalRetentionDays').value = String(config.JournalRetentionDays ?? 30);

            await Promise.all([loadLibraries(), loadJournal(), refreshStatusOnce()]);
            scheduleAllTemplatePreviews();
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    async function saveConfiguration(evt) {
        evt.preventDefault();
        Dashboard.showLoadingMsg();
        try {
            syncLibraryDomIntoState();

            const enabledIds = [];
            const perLibrarySettings = {};
            librariesState.forEach(lib => {
                if (lib.IsEnabled) {
                    enabledIds.push(lib.Id);
                }
                perLibrarySettings[lib.Id] = lib.Settings;
            });

            const config = await ApiClient.getPluginConfiguration(PLUGIN_ID);
            config.EnabledLibraryIds = enabledIds;
            config.PerLibrarySettings = perLibrarySettings;

            config.MovieFileTemplate = getEl('txtMovieFileTemplate').value.trim();
            config.MovieFolderTemplate = getEl('txtMovieFolderTemplate').value.trim();
            config.EpisodeFileTemplate = getEl('txtEpisodeFileTemplate').value.trim();
            config.SeriesFolderTemplate = getEl('txtSeriesFolderTemplate').value.trim();
            config.SeasonFolderTemplate = getEl('txtSeasonFolderTemplate').value.trim();
            config.SidecarExtensions = getEl('txtSidecarExtensions').value
                .split(',')
                .map(s => s.trim())
                .filter(Boolean);
            config.SpaceReplacement = getEl('selSpaceReplacement').value;
            config.IllegalCharacterReplacement = getEl('txtIllegalCharReplacement').value;

            config.EnableActivePlaybackGuard = getEl('chkEnableActivePlaybackGuard').checked;
            config.RequireMetadataMatch = getEl('chkRequireMetadataMatch').checked;
            config.DefaultDryRun = getEl('chkDefaultDryRun').checked;
            config.EnableMovieFolderRenaming = getEl('chkEnableMovieFolderRenaming').checked;
            config.EnableSeriesFolderRenaming = getEl('chkEnableSeriesFolderRenaming').checked;
            config.EnableSeasonFolderRenaming = getEl('chkEnableSeasonFolderRenaming').checked;
            config.EnableRealtimeRenaming = getEl('chkEnableRealtimeRenaming').checked;
            config.RealtimeDebounceSeconds = parseInt(getEl('rngRealtimeDebounce').value, 10) || 20;
            config.HardlinkAction = parseInt(getEl('selHardlinkAction').value, 10) || 0;
            config.JournalRetentionDays = parseInt(getEl('selJournalRetentionDays').value, 10);

            const saveResult = await ApiClient.updatePluginConfiguration(PLUGIN_ID, config);
            await apiFetchJson('Plugins/Renamer/Libraries', 'POST', {
                EnabledLibraryIds: enabledIds,
                PerLibrarySettings: perLibrarySettings
            });

            Dashboard.processPluginConfigurationUpdateResult(saveResult);
        } catch (err) {
            showToast('Failed saving configuration: ' + (err.message || err));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    function renderStatusBadges(op) {
        const badges = [];
        const matchVal = op.MatchStatus;
        if (matchVal === 1 || matchVal === 'Matched') {
            badges.push('<span class="renamer-badge badge-matched">Matched</span>');
        } else if (matchVal === 2 || matchVal === 'Unmatched') {
            badges.push('<span class="renamer-badge badge-unmatched">Unmatched / Missing ID</span>');
        }

        if (op.IsActiveInPlayback) {
            badges.push('<span class="renamer-badge badge-playing">In Playback</span>');
        }
        if ((op.HardlinkCount || 1) > 1) {
            badges.push(`<span class="renamer-badge badge-hardlink">Hardlinks: ${escapeHtml(op.HardlinkCount)}</span>`);
        }
        if (op.IsDryRunOnlyLibrary) {
            badges.push('<span class="renamer-badge badge-dryrun">Dry-Run Only</span>');
        }
        if (op.CanExecute && !op.IsDryRunOnlyLibrary) {
            badges.push('<span class="renamer-badge badge-ready">Ready</span>');
        } else if (!op.CanExecute) {
            badges.push('<span class="renamer-badge badge-skipped">Skipped</span>');
        }

        return badges.join('');
    }

    function formatOpType(typeVal) {
        if (typeVal === 1 || typeVal === 'SidecarFile') return 'Sidecar';
        if (typeVal === 2 || typeVal === 'ParentFolder') return 'Folder';
        return 'Media';
    }

    function renderOperationsTable(operations) {
        const container = getEl('diffResultsContainer');
        const summaryLbl = getEl('lblDiffSummary');
        const actionableOps = (operations || []).filter(o => o.CanExecute && !o.IsDryRunOnlyLibrary);

        if (actionableOps.length === 0) {
            summaryLbl.textContent = '0 actionable files.';
            container.innerHTML = '<div class="fieldDescription">No actionable files found in the enabled libraries.</div>';
            return;
        }

        summaryLbl.textContent = `${actionableOps.length} actionable ${actionableOps.length === 1 ? 'file' : 'files'}`;

        const rows = actionableOps.map(op => `
            <tr>
                <td>
                    <strong>${escapeHtml(op.ItemName)}</strong><br/>
                    <span class="renamer-badge badge-type">${escapeHtml(formatOpType(op.OperationType))}</span>
                </td>
                <td class="renamer-path-diff">
                    <div class="renamer-path-src">${escapeHtml(op.SourcePath)}</div>
                    <div class="renamer-path-dst">&rarr; ${escapeHtml(op.TargetPath)}</div>
                </td>
                <td>
                    <div>${renderStatusBadges(op)}</div>
                    ${op.StatusMessage ? `<div class="fieldDescription" style="margin-top:0.25rem;">${escapeHtml(op.StatusMessage)}</div>` : ''}
                </td>
            </tr>`).join('');

        container.innerHTML = `
            <table class="renamer-table">
                <thead>
                    <tr>
                        <th style="width:20%;">Item</th>
                        <th style="width:52%;">Source &rarr; Target Path</th>
                        <th style="width:28%;">Safety &amp; Status</th>
                    </tr>
                </thead>
                <tbody>${rows}</tbody>
            </table>`;
    }

    async function runPreviewDiff() {
        Dashboard.showLoadingMsg();
        try {
            syncLibraryDomIntoState();
            const targetLibraryIds = librariesState.filter(l => l.IsEnabled).map(l => l.Id);
            const ops = await apiFetchJson('Plugins/Renamer/Preview', 'POST', {
                LibraryIds: targetLibraryIds
            });
            renderOperationsTable(ops);
        } catch (err) {
            showToast('Preview failed: ' + (err.message || err));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    function updateStatusBox(snapshot) {
        const box = getEl('liveStatusBox');
        if (!snapshot) return;

        if (snapshot.IsRunning) {
            box.style.display = 'block';
            const pct = Math.round(snapshot.ProgressPercentage || 0);
            getEl('lblStatusActivity').textContent = snapshot.CurrentActivity || 'Processing...';
            getEl('lblStatusPercent').textContent = pct + '%';
            getEl('barStatusFill').style.width = pct + '%';
        } else {
            box.style.display = 'none';
        }
    }

    async function refreshStatusOnce() {
        try {
            const snap = await apiFetchJson('Plugins/Renamer/Status', 'GET');
            updateStatusBox(snap);
            return snap;
        } catch {
            return null;
        }
    }

    function startStatusPolling() {
        stopStatusPolling();
        statusPollTimer = setInterval(async () => {
            const snap = await refreshStatusOnce();
            if (snap && !snap.IsRunning) {
                stopStatusPolling();
            }
        }, 1000);
    }

    function stopStatusPolling() {
        if (statusPollTimer) {
            clearInterval(statusPollTimer);
            statusPollTimer = null;
        }
    }

    async function runExecuteNow() {
        syncLibraryDomIntoState();
        const targetLibraryIds = librariesState.filter(l => l.IsEnabled).map(l => l.Id);
        if (targetLibraryIds.length === 0) {
            showToast('No libraries are enabled. Enable at least one library before running.');
            return;
        }

        if (!window.confirm('Execute file and folder renaming on disk now? All moves will be recorded in the SQLite rollback journal.')) {
            return;
        }

        getEl('liveStatusBox').style.display = 'block';
        getEl('lblStatusActivity').textContent = 'Starting rename batch...';
        getEl('lblStatusPercent').textContent = '0%';
        getEl('barStatusFill').style.width = '0%';
        startStatusPolling();

        try {
            const summary = await apiFetchJson('Plugins/Renamer/Execute', 'POST', {
                LibraryIds: targetLibraryIds,
                DryRun: false
            });
            stopStatusPolling();
            updateStatusBox({ IsRunning: false });
            renderOperationsTable(summary.Operations || []);
            await loadJournal();

            const errNote = summary.Errors && summary.Errors.length > 0
                ? ` (${summary.Errors.length} errors)`
                : '';
            showToast(`Batch ${summary.BatchId} complete: ${summary.RenamedCount} renamed, ${summary.SkippedCount} skipped${errNote}.`);
        } catch (err) {
            stopStatusPolling();
            updateStatusBox({ IsRunning: false });
            showToast('Execution failed: ' + (err.message || err));
        }
    }

    function renderCleanupResults(summary) {
        const container = getEl('cleanupResultsContainer');
        const count = summary.DryRun ? summary.WouldDeleteCount : summary.DeletedCount;
        const action = summary.DryRun ? 'would be deleted' : 'deleted';
        const items = summary.Items || [];
        const rows = items.map(item => `
            <tr>
                <td>${escapeHtml(item.Status)}</td>
                <td>${escapeHtml(item.Path)}</td>
                <td>${(Number(item.SizeBytes || 0) / (1024 * 1024)).toFixed(2)} MB</td>
                <td>${escapeHtml(item.Message || '')}</td>
            </tr>`).join('');
        container.innerHTML = `
            <p class="fieldDescription">${count} folder(s) ${action}; ${summary.ErrorCount} error(s). Root folders were protected.</p>
            ${rows ? `<table class="stripedTable"><thead><tr><th>Status</th><th>Folder</th><th>Size</th><th>Details</th></tr></thead><tbody>${rows}</tbody></table>` : ''}`;
    }

    async function runFolderCleanup() {
        const libraryId = getEl('selCleanupLibrary').value;
        const thresholdMegabytes = Number(getEl('txtCleanupThresholdMb').value);
        const dryRun = getEl('chkCleanupDryRun').checked;
        if (!libraryId) {
            showToast('Select a library before scanning folders.');
            return;
        }
        if (!Number.isSafeInteger(thresholdMegabytes) || thresholdMegabytes < 0) {
            showToast('Enter a non-negative whole-number size threshold in MB.');
            return;
        }
        if (!dryRun && !window.confirm(
            'Permanently delete every matching subfolder and all files in it from this library? This cannot be undone. The library root itself is protected.'))
        {
            return;
        }

        Dashboard.showLoadingMsg();
        try {
            const summary = await apiFetchJson('Plugins/Renamer/CleanupFolders', 'POST', {
                LibraryId: libraryId,
                ThresholdMegabytes: thresholdMegabytes,
                DryRun: dryRun
            });
            renderCleanupResults(summary);
            showToast(dryRun
                ? `Dry run complete: ${summary.WouldDeleteCount} folder(s) would be deleted.`
                : `Cleanup complete: ${summary.DeletedCount} folder(s) deleted, ${summary.ErrorCount} error(s).`);
        } catch (err) {
            showToast('Folder cleanup failed: ' + (err.message || err));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    async function loadJournal() {
        const container = getEl('journalContainer');
        try {
            const batches = await apiFetchJson('Plugins/Renamer/Journal?limit=25', 'GET');
            if (!batches || batches.length === 0) {
                container.innerHTML = '<div class="fieldDescription">No transaction batches recorded yet.</div>';
                return;
            }

            const rows = batches.map(b => {
                const canUndo = b.Status !== 'RolledBack' && b.ItemCount > 0;
                return `
                    <tr>
                        <td style="font-family:monospace;">${escapeHtml(b.Id)}</td>
                        <td>${escapeHtml(b.Timestamp)}</td>
                        <td><span class="renamer-badge badge-type">${escapeHtml(b.TriggerType)}</span></td>
                        <td>${escapeHtml(b.ItemCount)}</td>
                        <td>${escapeHtml(b.Status)}</td>
                        <td>
                            <button is="emby-button" type="button" class="raised button-alt btn-view-batch" data-batch-id="${escapeHtml(b.Id)}" style="padding:0.25rem 0.6rem;font-size:0.82em;">
                                <span>Inspect</span>
                            </button>
                            ${canUndo ? `
                            <button is="emby-button" type="button" class="raised btn-undo-batch" data-batch-id="${escapeHtml(b.Id)}" style="padding:0.25rem 0.6rem;font-size:0.82em;background:#c62828;color:#fff;">
                                <span>Undo</span>
                            </button>` : ''}
                        </td>
                    </tr>`;
            }).join('');

            container.innerHTML = `
                <table class="renamer-table">
                    <thead>
                        <tr>
                            <th>Batch ID</th>
                            <th>Timestamp (UTC)</th>
                            <th>Trigger</th>
                            <th>Moved</th>
                            <th>Status</th>
                            <th>Actions</th>
                        </tr>
                    </thead>
                    <tbody>${rows}</tbody>
                </table>`;
        } catch (err) {
            container.innerHTML = '<div class="fieldDescription">Unable to load journal: ' + escapeHtml(err.message || err) + '</div>';
        }
    }

    async function inspectBatch(batchId) {
        const detail = getEl('journalEntriesDetail');
        try {
            const entries = await apiFetchJson('Plugins/Renamer/Journal/' + encodeURIComponent(batchId), 'GET');
            if (!entries || entries.length === 0) {
                detail.innerHTML = `<div class="fieldDescription">Batch ${escapeHtml(batchId)} has no recorded file moves.</div>`;
                return;
            }

            const rows = entries.map(e => `
                <tr>
                    <td class="renamer-path-diff">
                        <div class="renamer-path-src">${escapeHtml(e.SourcePath)}</div>
                        <div class="renamer-path-dst">&rarr; ${escapeHtml(e.TargetPath)}</div>
                    </td>
                    <td>${e.RolledBack ? '<span class="renamer-badge badge-unmatched">Rolled Back</span>' : '<span class="renamer-badge badge-matched">Committed</span>'}</td>
                </tr>`).join('');

            detail.innerHTML = `
                <h4 style="margin:0.4rem 0;">Entries for Batch <code>${escapeHtml(batchId)}</code></h4>
                <table class="renamer-table">
                    <thead>
                        <tr>
                            <th>Recorded Move</th>
                            <th>State</th>
                        </tr>
                    </thead>
                    <tbody>${rows}</tbody>
                </table>`;
        } catch (err) {
            showToast('Could not load batch entries: ' + (err.message || err));
        }
    }

    async function undoBatch(batchId) {
        if (!window.confirm(`Roll back all file moves from batch ${batchId}?`)) {
            return;
        }

        Dashboard.showLoadingMsg();
        try {
            const res = await apiFetchJson('Plugins/Renamer/Undo', 'POST', { BatchId: batchId });
            await loadJournal();
            getEl('journalEntriesDetail').innerHTML = '';

            if (res.Success) {
                showToast(`Rollback succeeded: restored ${res.RestoredCount} items.`);
            } else {
                showToast(`Rollback completed with errors (${res.RestoredCount} restored): ${(res.Errors || []).join('; ')}`);
            }
        } catch (err) {
            showToast('Rollback failed: ' + (err.message || err));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    async function pruneJournalNow() {
        Dashboard.showLoadingMsg();
        try {
            const days = parseInt(getEl('selJournalRetentionDays').value, 10);
            const res = await apiFetchJson('Plugins/Renamer/Journal/Prune', 'POST', { RetentionDays: days });
            await loadJournal();
            showToast(`Journal retention cleanup complete (${res.PrunedCount} expired records removed, window: ${res.RetentionDays} days).`);
        } catch (err) {
            showToast('Journal prune failed: ' + (err.message || err));
        } finally {
            Dashboard.hideLoadingMsg();
        }
    }

    function setLibrarySelectionFilter(predicate) {
        syncLibraryDomIntoState();
        librariesState.forEach(lib => {
            lib.IsEnabled = predicate(lib);
            if (lib.Settings) {
                lib.Settings.IsEnabled = lib.IsEnabled;
            }
        });
        renderLibraries();
    }

    function bindEvents() {
        if (view.getAttribute('data-renamer-bound') === 'true') {
            return;
        }
        view.setAttribute('data-renamer-bound', 'true');

        getEl('RenamerConfigForm').addEventListener('submit', saveConfiguration);

        getEl('btnSelectAllLibs').addEventListener('click', () => setLibrarySelectionFilter(() => true));
        getEl('btnDeselectAllLibs').addEventListener('click', () => setLibrarySelectionFilter(() => false));
        getEl('btnSelectMovieLibs').addEventListener('click', () =>
            setLibrarySelectionFilter(l => (l.CollectionType || '').toLowerCase() === 'movies'));
        getEl('btnSelectTvLibs').addEventListener('click', () =>
            setLibrarySelectionFilter(l => (l.CollectionType || '').toLowerCase() === 'tvshows'));
        getEl('btnRefreshLibs').addEventListener('click', loadLibraries);

        getEl('rngRealtimeDebounce').addEventListener('input', e => {
            getEl('lblDebounceValue').textContent = e.target.value;
        });

        view.querySelectorAll('[data-preview-target]').forEach(inputEl => {
            inputEl.addEventListener('focus', () => {
                lastFocusedTemplateInput = inputEl;
            });
            inputEl.addEventListener('input', () => {
                clearTimeout(validationDebounceTimers[inputEl.id]);
                validationDebounceTimers[inputEl.id] = setTimeout(() => validateTemplateInput(inputEl), 220);
            });
        });

        getEl('selSpaceReplacement').addEventListener('change', scheduleAllTemplatePreviews);
        getEl('txtIllegalCharReplacement').addEventListener('input', scheduleAllTemplatePreviews);

        getEl('tokenChipBar').addEventListener('click', e => {
            const chip = e.target.closest('.renamer-chip');
            if (!chip) return;
            const token = chip.getAttribute('data-token') || '';
            const targetInput = lastFocusedTemplateInput || getEl('txtMovieFileTemplate');
            const start = targetInput.selectionStart ?? targetInput.value.length;
            const end = targetInput.selectionEnd ?? targetInput.value.length;
            targetInput.value = targetInput.value.slice(0, start) + token + targetInput.value.slice(end);
            targetInput.focus();
            validateTemplateInput(targetInput);
        });

        getEl('btnPreviewDiff').addEventListener('click', runPreviewDiff);
        getEl('btnExecuteNow').addEventListener('click', runExecuteNow);
        getEl('btnCleanupFolders').addEventListener('click', runFolderCleanup);
        getEl('btnRefreshJournal').addEventListener('click', loadJournal);
        getEl('btnPruneJournal').addEventListener('click', pruneJournalNow);

        getEl('journalContainer').addEventListener('click', e => {
            const viewBtn = e.target.closest('.btn-view-batch');
            if (viewBtn) {
                inspectBatch(viewBtn.getAttribute('data-batch-id'));
                return;
            }
            const undoBtn = e.target.closest('.btn-undo-batch');
            if (undoBtn) {
                undoBatch(undoBtn.getAttribute('data-batch-id'));
            }
        });
    }

    view.addEventListener('viewshow', () => {
        bindEvents();
        loadConfiguration();
    });

    view.addEventListener('viewhide', () => {
        stopStatusPolling();
    });
}
