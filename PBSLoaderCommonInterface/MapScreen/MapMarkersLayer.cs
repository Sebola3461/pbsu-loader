using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonInterface.MapView;
using UnityEngine;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>Marcadores que os outros mods põem no mapa por <see cref="TripMap"/>.</summary>
    internal sealed class MapMarkersLayer
    {
        readonly Transform _parent;
        readonly Dictionary<(string Owner, int Id), MapMarkerView> _views = new();
        readonly List<TripMapMarker> _collected = new();
        readonly HashSet<(string Owner, int Id)> _present = new();

        internal MapMarkersLayer(Transform parent) => _parent = parent;

        internal void Update(MapViewport viewport)
        {
            _present.Clear();
            foreach (string owner in TripMap.Sources.Keys.ToArray())
            {
                _collected.Clear();
                Sdk.Seguro(() => TripMap.Sources[owner](_collected), "Marcadores do mapa de " + owner);
                foreach (TripMapMarker marker in _collected) Place(viewport, owner, marker);
            }
            foreach ((string Owner, int Id) gone in _views.Keys.Where(key => !_present.Contains(key)).ToArray())
                if (_views.Remove(gone, out MapMarkerView view)) view.Destroy();
        }

        void Place(MapViewport viewport, string owner, TripMapMarker marker)
        {
            (string, int) key = (owner, marker.Id);
            string name = marker.Name ?? "";
            if (_views.TryGetValue(key, out MapMarkerView view) && (view.Name != name || view.Color != marker.Color))
            {
                view.Destroy();
                view = null;
            }
            _views[key] = view ??= new MapMarkerView(_parent, marker.Color, name);
            _present.Add(key);
            view.Place(viewport, MapSession.ToMap(marker.WorldPosition), marker.HeadingDegrees);
        }
    }
}
