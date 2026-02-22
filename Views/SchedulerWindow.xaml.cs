using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using Xydra.Core;

namespace Xydra.Views
{
    public partial class SchedulerWindow : Window
    {
        private readonly DownloadScheduler _scheduler;
        private readonly ObservableCollection<ScheduleTaskViewModel> _taskViewModels = new();
        
        public SchedulerWindow(DownloadScheduler scheduler)
        {
            InitializeComponent();
            
            _scheduler = scheduler;
            _scheduler.TasksChanged += RefreshTaskList;
            
            TaskList.ItemsSource = _taskViewModels;
            
            InitializeComboBoxes();
            ScheduleTypeCombo.SelectedIndex = 0;
            ActionCombo.SelectedIndex = 0;
            
            EnabledCheckbox.IsChecked = _scheduler.IsEnabled;
            
            RefreshTaskList();
        }
        
        private void InitializeComboBoxes()
        {
            // Hours
            for (int i = 0; i < 24; i++)
            {
                var item = $"{i:D2}:00";
                HourCombo.Items.Add(item);
                StartHourCombo.Items.Add(item);
                EndHourCombo.Items.Add(item);
            }
            HourCombo.SelectedIndex = 0;
            StartHourCombo.SelectedIndex = 23;
            EndHourCombo.SelectedIndex = 6;
            
            // Minutes
            for (int i = 0; i < 60; i += 5)
            {
                var item = $":{i:D2}";
                MinuteCombo.Items.Add(item);
                StartMinuteCombo.Items.Add(item);
                EndMinuteCombo.Items.Add(item);
            }
            MinuteCombo.SelectedIndex = 0;
            StartMinuteCombo.SelectedIndex = 0;
            EndMinuteCombo.SelectedIndex = 0;
            
            DatePicker.SelectedDate = DateTime.Today;
        }
        
        private void RefreshTaskList()
        {
            Dispatcher.BeginInvoke(() =>
            {
                _taskViewModels.Clear();
                
                var tasks = _scheduler.GetAllTasks();
                foreach (var task in tasks)
                {
                    _taskViewModels.Add(new ScheduleTaskViewModel(task));
                }
                
                TaskCountText.Text = $" ({tasks.Count})";
                EmptyState.Visibility = tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                TaskList.Visibility = tasks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            });
        }
        
        private void ScheduleType_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // Skip if UI not fully initialized
            if (TimePanel == null || DatePanel == null || DaysPanel == null || TimeRangePanel == null)
                return;
                
            if (ScheduleTypeCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item)
            {
                var type = item.Tag?.ToString();
                
                TimePanel.Visibility = type is "Once" or "Daily" or "Weekly" ? Visibility.Visible : Visibility.Collapsed;
                DatePanel.Visibility = type == "Once" ? Visibility.Visible : Visibility.Collapsed;
                DaysPanel.Visibility = type == "Weekly" ? Visibility.Visible : Visibility.Collapsed;
                TimeRangePanel.Visibility = type == "TimeRange" ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        
        private void AddTask_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var name = TaskNameBox.Text.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    System.Windows.MessageBox.Show("Please enter a task name.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                
                var scheduleType = GetSelectedScheduleType();
                var action = GetSelectedAction();
                
                var task = new ScheduledTask
                {
                    Name = name,
                    Type = scheduleType,
                    Action = action
                };
                
                switch (scheduleType)
                {
                    case ScheduleType.Once:
                        var date = DatePicker.SelectedDate ?? DateTime.Today;
                        var time = GetSelectedTime(HourCombo, MinuteCombo);
                        task.ScheduledTime = date.Date.Add(time);
                        task.Description = $"Once at {task.ScheduledTime:g}";
                        break;
                        
                    case ScheduleType.Daily:
                        task.ScheduledTime = DateTime.Today.Add(GetSelectedTime(HourCombo, MinuteCombo));
                        task.Description = $"Daily at {task.ScheduledTime:HH:mm}";
                        break;
                        
                    case ScheduleType.Weekly:
                        task.ScheduledTime = DateTime.Today.Add(GetSelectedTime(HourCombo, MinuteCombo));
                        task.DaysOfWeek = GetSelectedDays();
                        if (task.DaysOfWeek.Count == 0)
                        {
                            System.Windows.MessageBox.Show("Please select at least one day.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        var daysStr = string.Join(", ", task.DaysOfWeek.Select(d => d.ToString().Substring(0, 3)));
                        task.Description = $"Weekly on {daysStr} at {task.ScheduledTime:HH:mm}";
                        break;
                        
                    case ScheduleType.TimeRange:
                        task.StartTime = GetSelectedTime(StartHourCombo, StartMinuteCombo);
                        task.EndTime = GetSelectedTime(EndHourCombo, EndMinuteCombo);
                        task.Description = $"From {task.StartTime:hh\\:mm} to {task.EndTime:hh\\:mm}";
                        break;
                }
                
                if (action == ScheduleAction.LimitSpeed)
                {
                    if (long.TryParse(SpeedLimitBox.Text, out var speedKb))
                    {
                        task.SpeedLimit = speedKb * 1024;
                        task.Description += $" - Limit: {speedKb} KB/s";
                    }
                }
                
                _scheduler.AddTask(task);
                TaskNameBox.Text = "";
                
                System.Windows.MessageBox.Show("Task added successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Error adding task: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        
        private ScheduleType GetSelectedScheduleType()
        {
            if (ScheduleTypeCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item)
            {
                return item.Tag?.ToString() switch
                {
                    "Once" => ScheduleType.Once,
                    "Daily" => ScheduleType.Daily,
                    "Weekly" => ScheduleType.Weekly,
                    "TimeRange" => ScheduleType.TimeRange,
                    _ => ScheduleType.Once
                };
            }
            return ScheduleType.Once;
        }
        
        private ScheduleAction GetSelectedAction()
        {
            if (ActionCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item)
            {
                return item.Tag?.ToString() switch
                {
                    "StartQueue" => ScheduleAction.StartQueue,
                    "PauseAll" => ScheduleAction.PauseAll,
                    "ResumeAll" => ScheduleAction.ResumeAll,
                    "StopAll" => ScheduleAction.StopAll,
                    "LimitSpeed" => ScheduleAction.LimitSpeed,
                    "AllowDownloads" => ScheduleAction.AllowDownloads,
                    _ => ScheduleAction.StartQueue
                };
            }
            return ScheduleAction.StartQueue;
        }
        
        private TimeSpan GetSelectedTime(System.Windows.Controls.ComboBox hourCombo, System.Windows.Controls.ComboBox minuteCombo)
        {
            int hour = hourCombo.SelectedIndex;
            int minute = minuteCombo.SelectedIndex * 5;
            return new TimeSpan(hour, minute, 0);
        }
        
        private List<DayOfWeek> GetSelectedDays()
        {
            var days = new List<DayOfWeek>();
            if (ChkMon.IsChecked == true) days.Add(DayOfWeek.Monday);
            if (ChkTue.IsChecked == true) days.Add(DayOfWeek.Tuesday);
            if (ChkWed.IsChecked == true) days.Add(DayOfWeek.Wednesday);
            if (ChkThu.IsChecked == true) days.Add(DayOfWeek.Thursday);
            if (ChkFri.IsChecked == true) days.Add(DayOfWeek.Friday);
            if (ChkSat.IsChecked == true) days.Add(DayOfWeek.Saturday);
            if (ChkSun.IsChecked == true) days.Add(DayOfWeek.Sunday);
            return days;
        }
        
        private void DeleteTask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn && btn.Tag is string taskId)
            {
                var result = System.Windows.MessageBox.Show("Delete this scheduled task?", "Confirm", 
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                
                if (result == MessageBoxResult.Yes)
                {
                    _scheduler.RemoveTask(taskId);
                }
            }
        }
        
        private void ClearAll_Click(object sender, RoutedEventArgs e)
        {
            var result = System.Windows.MessageBox.Show("Clear all scheduled tasks?", "Confirm", 
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            
            if (result == MessageBoxResult.Yes)
            {
                _scheduler.ClearAllTasks();
            }
        }
        
        private void Enabled_Changed(object sender, RoutedEventArgs e)
        {
            if (_scheduler != null)
            {
                _scheduler.IsEnabled = EnabledCheckbox.IsChecked == true;
            }
        }
        
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
        
        protected override void OnClosed(EventArgs e)
        {
            _scheduler.TasksChanged -= RefreshTaskList;
            base.OnClosed(e);
        }
    }
    
    public class ScheduleTaskViewModel
    {
        private readonly ScheduledTask _task;
        
        public ScheduleTaskViewModel(ScheduledTask task)
        {
            _task = task;
        }
        
        public string Id => _task.Id;
        public string Name => _task.Name;
        public string? Description => _task.Description;
        
        public string Icon => _task.Action switch
        {
            ScheduleAction.StartQueue => "▶",
            ScheduleAction.PauseAll => "⏸",
            ScheduleAction.ResumeAll => "▶",
            ScheduleAction.StopAll => "⏹",
            ScheduleAction.LimitSpeed => "🐢",
            ScheduleAction.AllowDownloads => "✅",
            _ => "⏰"
        };
        
        public string TimeDisplay => _task.Type switch
        {
            ScheduleType.Once => $"Once: {_task.ScheduledTime:g}",
            ScheduleType.Daily => $"Daily at {_task.ScheduledTime:HH:mm}",
            ScheduleType.Weekly => $"Weekly at {_task.ScheduledTime:HH:mm}",
            ScheduleType.TimeRange => $"{_task.StartTime:hh\\:mm} - {_task.EndTime:hh\\:mm}",
            _ => ""
        };
        
        public string StatusText => _task.Status.ToString();
    }
}
