using System;
using System.Globalization;
using UnityEngine;

namespace Game.UI.Notice
{
    internal sealed class CraftFailureNotice
    {
        private const float NoticeDurationSeconds = 4f;

        [Serializable]
        private sealed class SavedState
        {
            public string lastFailureTaskId;
            public long lastFailureRevision = -1;
            public int unreadCount;
            public string activeTaskId;
            public long activeTaskRevision;
            public long activeTaskEndsAt;
        }

        private readonly string keyPrefix;
        private readonly string message;
        private string key;
        private SavedState state = new SavedState();
        private float retryShowAt;

        public CraftFailureNotice(string keyPrefix, string message)
        {
            this.keyPrefix = keyPrefix;
            this.message = message;
        }

        public void BindCharacter(long characterDbId)
        {
            key = keyPrefix + characterDbId.ToString(CultureInfo.InvariantCulture);
            retryShowAt = 0f;
            string saved = PlayerPrefs.GetString(key, string.Empty);
            try
            {
                state = !string.IsNullOrEmpty(saved)
                    ? JsonUtility.FromJson<SavedState>(saved) ?? new SavedState()
                    : new SavedState();
            }
            catch (ArgumentException)
            {
                state = new SavedState();
            }
        }

        public void Record(string taskId, long revision)
        {
            if (TryRecord(taskId, revision))
                Save();
        }

        public void ObserveForgingSnapshot(string taskId, bool? succeeded,
            long endsAt, long revision, long serverTime)
        {
            if (revision < state.activeTaskRevision)
                return;
            if (taskId != null && !succeeded.HasValue)
            {
                if (state.activeTaskId == taskId && state.activeTaskRevision == revision
                    && state.activeTaskEndsAt == endsAt)
                    return;
                state.activeTaskId = taskId;
                state.activeTaskRevision = revision;
                state.activeTaskEndsAt = endsAt;
                Save();
                return;
            }

            bool recorded = succeeded == false && TryRecord(taskId, revision);
            // Failed forging is cleared in one revision. A successful task
            // becomes ready first and advances another revision when claimed.
            if (taskId == null && state.activeTaskId != null
                && revision > state.activeTaskRevision
                && revision - state.activeTaskRevision == 1
                && serverTime >= state.activeTaskEndsAt)
                recorded = TryRecord(state.activeTaskId, revision);
            if (state.activeTaskId != null)
            {
                state.activeTaskId = null;
                state.activeTaskRevision = 0;
                state.activeTaskEndsAt = 0;
                recorded = true;
            }
            if (recorded)
                Save();
        }

        public void TryShow()
        {
            int count = state.unreadCount;
            if (count <= 0 || Time.unscaledTime < retryShowAt)
                return;
            string text = count == 1 ? message : message + "（"
                + count.ToString(CultureInfo.InvariantCulture) + "次）";
            if (!GameNoticeService.TryShowWhenIdle(text, NoticeDurationSeconds))
            {
                retryShowAt = Time.unscaledTime + 0.25f;
                return;
            }
            state.unreadCount = 0;
            Save();
        }

        private bool TryRecord(string taskId, long revision)
        {
            if (string.IsNullOrWhiteSpace(taskId)
                || revision <= state.lastFailureRevision
                || string.Equals(taskId, state.lastFailureTaskId, StringComparison.Ordinal))
                return false;
            state.lastFailureTaskId = taskId;
            state.lastFailureRevision = revision;
            state.unreadCount++;
            return true;
        }

        private void Save()
        {
            PlayerPrefs.SetString(key, JsonUtility.ToJson(state));
            PlayerPrefs.Save();
        }
    }
}
