using System;
using System.Collections.ObjectModel;

namespace GammaSandbox.Models;

// Also guards row edits queued before the UI became disabled and direct collection edits.
internal sealed class AcquisitionSettingsCollection<T> : ObservableCollection<T>
{
    internal Func<bool>? CanEditConfiguration { get; set; }
    private bool CanEdit => CanEditConfiguration?.Invoke() != false;
    protected override void InsertItem(int index,T item)
    {
        if(!CanEdit) return;
        Bind(item); base.InsertItem(index,item);
    }
    protected override void SetItem(int index,T item)
    {
        if(!CanEdit) return;
        Bind(item); base.SetItem(index,item);
    }
    protected override void RemoveItem(int index) { if(CanEdit) base.RemoveItem(index); }
    protected override void ClearItems() { if(CanEdit) base.ClearItems(); }
    protected override void MoveItem(int oldIndex,int newIndex) { if(CanEdit) base.MoveItem(oldIndex,newIndex); }
    private void Bind(T item)
    {
        Func<bool> canEdit=()=>CanEdit;
        if(item is SourceNuclideItem nuclide) nuclide.CanEditConfiguration=canEdit;
        if(item is DiscreteLineItem line) line.CanEditConfiguration=canEdit;
        if(item is SpectrumBinItem bin) bin.CanEditConfiguration=canEdit;
    }
}
