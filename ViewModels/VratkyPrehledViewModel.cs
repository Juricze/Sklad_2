using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sklad_2.Models;
using Sklad_2.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace Sklad_2.ViewModels
{
    public partial class VratkyPrehledViewModel : ObservableObject
    {
        private readonly IDataService _dataService;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(LoadReturnsCommand))]
        private bool isLoading;

        public ObservableCollection<Return> Returns { get; } = new ObservableCollection<Return>();
        public List<DateFilterType> FilterOptions { get; } = Enum.GetValues(typeof(DateFilterType)).Cast<DateFilterType>().ToList();

        [ObservableProperty]
        private Return selectedReturn;

        partial void OnSelectedReturnChanged(Return value)
        {
            // Notify UI about changes in nested properties when SelectedReturn changes
            OnPropertyChanged(nameof(SelectedReturn.ReturnId));
            OnPropertyChanged(nameof(SelectedReturn.ReturnDateFormatted));
            OnPropertyChanged(nameof(SelectedReturn.OriginalReceiptId));
            OnPropertyChanged(nameof(SelectedReturn.OriginalReceiptDisplay));
            OnPropertyChanged(nameof(SelectedReturn.TotalRefundAmountFormatted));
            // Add more if needed for other nested properties
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsCustomFilterVisible))]
        private DateFilterType selectedFilterType = DateFilterType.Daily;

        [ObservableProperty]
        private DateTimeOffset? filterStartDate = DateTimeOffset.Now;

        [ObservableProperty]
        private DateTimeOffset? filterEndDate = DateTimeOffset.Now;

        public bool IsCustomFilterVisible => SelectedFilterType == DateFilterType.Custom;

        public VratkyPrehledViewModel(IDataService dataService)
        {
            _dataService = dataService;
        }

        partial void OnSelectedFilterTypeChanged(DateFilterType value)
        {
            if (IsLoading) return;
            LoadReturnsCommand.Execute(null);
        }

        partial void OnFilterStartDateChanged(DateTimeOffset? value)
        {
            if (IsLoading) return;
            if (SelectedFilterType == DateFilterType.Custom && value.HasValue)
            {
                LoadReturnsCommand.Execute(null);
            }
        }

        partial void OnFilterEndDateChanged(DateTimeOffset? value)
        {
            if (IsLoading) return;
            if (SelectedFilterType == DateFilterType.Custom && value.HasValue)
            {
                LoadReturnsCommand.Execute(null);
            }
        }

        private bool CanLoad() => !IsLoading;

        [RelayCommand(CanExecute = nameof(CanLoad))]
        private async Task LoadReturnsAsync()
        {
            IsLoading = true;
            try
            {
                DateTime startDate;
                DateTime endDate;

                switch (SelectedFilterType)
                {
                    case DateFilterType.Daily:
                        startDate = DateTime.Today;
                        endDate = DateTime.Today.AddDays(1).AddTicks(-1);
                        break;
                    case DateFilterType.Weekly:
                        int currentDayOfWeek = (int)DateTime.Today.DayOfWeek;
                        int daysToSubtract = (currentDayOfWeek == 0) ? 6 : currentDayOfWeek - 1;
                        startDate = DateTime.Today.AddDays(-daysToSubtract);
                        endDate = startDate.AddDays(7).AddTicks(-1);
                        break;
                    case DateFilterType.Monthly:
                        startDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                        endDate = startDate.AddMonths(1).AddTicks(-1);
                        break;
                    case DateFilterType.Custom:
                        if (!FilterStartDate.HasValue || !FilterEndDate.HasValue)
                        {
                            // If dates are not set, use today as default
                            startDate = DateTime.Today;
                            endDate = DateTime.Today.AddDays(1).AddTicks(-1);
                        }
                        else
                        {
                            startDate = FilterStartDate.Value.Date;
                            endDate = FilterEndDate.Value.Date.AddDays(1).AddTicks(-1);
                        }
                        break;
                    default:
                        return;
                }

                Returns.Clear();
                var filteredReturns = await _dataService.GetReturnsAsync(startDate, endDate);
                foreach (var returnDoc in filteredReturns.OrderByDescending(r => r.ReturnDate))
                {
                    Returns.Add(returnDoc);
                }
            }
            finally
            {
                IsLoading = false;
            }
        }
    }
}
