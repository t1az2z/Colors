// Сохранение в веб-билде: persistentDataPath живёт в IndexedDB через файловую систему Emscripten.
// После записи файла сбрасываем её в IndexedDB сразу (SaveFiles.Flush), иначе закрытая вкладка теряет запись.
mergeInto(LibraryManager.library, {
  ColorsAction_SyncFs: function () {
    if (typeof FS === 'undefined' || !FS.syncfs) return;
    if (Module.colorsActionSyncing) { Module.colorsActionSyncAgain = true; return; }
    Module.colorsActionSyncing = true;
    var run = function () {
      FS.syncfs(false, function (err) {
        if (err) console.warn('ColorsAction save sync failed', err);
        if (Module.colorsActionSyncAgain) { Module.colorsActionSyncAgain = false; run(); return; }
        Module.colorsActionSyncing = false;
      });
    };
    run();
  }
});
