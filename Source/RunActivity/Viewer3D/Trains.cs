// COPYRIGHT 2009, 2010, 2011, 2012, 2013 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

using Microsoft.Xna.Framework;
using Orts.Simulation;
using Orts.Simulation.RollingStocks;
using Orts.Viewer3D.RollingStock;
using ORTS.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Orts.Viewer3D
{
    public class TrainDrawer
    {
        public static bool AndroidCullDistantTrainDetails { get; set; } = true;
        // P3 (opt-in, default false = zero visual loss): when true, hide bogie-internal
        // detail matrices (springs, brake rigging under BOGIE* hierarchy) beyond ~80 m.
        // Bogie frames, wheels and car bodies always stay visible. Wired from the Android
        // launcher switch via MainActivity intent extra 'cullBogieDetails'.
        public static bool AndroidCullDistantBogieDetails { get; set; } = false;

#if ANDROID
        // P1 disappearing-train diagnostic (zero visual/behavior change):
        // TrainDrawer.PrepareFrame flips AndroidTrainDiagActive on for one frame every ~5s;
        // SharedShape.PrepareFrame (Shapes.cs) reports per rolling-stock shape outcomes,
        // and we print one compact TrainDiag line. All counters/samples reset per tick.
        public static bool AndroidTrainDiagActive;
        static long _lastTrainDiagTicks;
        static int _trainDiagSubmitted;
        static int _trainDiagEmitted;
        static int _trainDiagCulledFov;
        static int _trainDiagCulledZero;
        static readonly List<string> _trainDiagSamples = new List<string>(5);

        /// <summary>
        /// Called by SharedShape.PrepareFrame for each rolling-stock shape once per frame,
        /// but only while AndroidTrainDiagActive. Tallies emission vs culling outcomes.
        /// </summary>
        internal static void AndroidRecordShapeResult(bool culledFov, int emittedPrims, bool lodViewingExtension, string shapeFilePath)
        {
            _trainDiagSubmitted++;
            if (emittedPrims > 0)
            {
                _trainDiagEmitted++;
                return;
            }
            if (culledFov)
                _trainDiagCulledFov++;
            else
                _trainDiagCulledZero++;
            if (_trainDiagSamples.Count < 5)
            {
                var name = shapeFilePath;
                var slash = name?.LastIndexOfAny(new[] { '/', '\\' }) ?? -1;
                if (slash >= 0 && slash + 1 < name.Length) name = name.Substring(slash + 1);
                _trainDiagSamples.Add(name + ":" + (culledFov ? "InFov" : "ZeroPrim") + ",lodExt=" + (lodViewingExtension ? 1 : 0));
            }
        }
#endif
        public static bool AndroidAggressiveTrainCulling { get; set; } = false;
        public static int AndroidTrainCullDistance { get; set; } = 75;

        readonly Viewer Viewer;

        // THREAD SAFETY:
        //   All accesses must be done in local variables. No modifications to the objects are allowed except by
        //   assignment of a new instance (possibly cloned and then modified).
        public Dictionary<TrainCar, TrainCarViewer> Cars = new Dictionary<TrainCar, TrainCarViewer>();
        List<TrainCar> VisibleCars = new List<TrainCar>();
        TrainCar PlayerCar;

        public TrainDrawer(Viewer viewer)
        {
            Viewer = viewer;
            Viewer.Simulator.QueryCarViewerLoaded += Simulator_QueryCarViewerLoaded;
        }

        void Simulator_QueryCarViewerLoaded(object sender, Simulator.QueryCarViewerLoadedEventArgs e)
        {
            var cars = Cars;
            if (cars.ContainsKey(e.Car))
                e.Loaded = true;
        }

        [CallOnThread("Loader")]
        public void Load()
        {
            var cancellation = Viewer.LoaderProcess.CancellationToken;
            var visibleCars = VisibleCars;
            var cars = Cars;
            if (visibleCars.Any(c => !cars.ContainsKey(c)) || cars.Keys.Any(c => !visibleCars.Contains(c)))
            {
                var newCars = new Dictionary<TrainCar, TrainCarViewer>();
                foreach (var car in visibleCars)
                {
                    if (cancellation.IsCancellationRequested)
                        break;
                    try
					{
						if (cars.ContainsKey(car))
							newCars.Add(car, cars[car]);
						else
							newCars.Add(car, LoadCar(car));
					}
					catch (Exception error) 
                    {
                        Trace.WriteLine(new FileLoadException(car.WagFilePath, error));
                    }
                }
                Cars = newCars;
				//for those cars not visible now, will unload them (to remove attached sound)
				foreach (var car in cars)
				{
					if (!visibleCars.Contains(car.Key))
					{
						car.Value.Unload();
					}
				}
			}

            // Ensure the player locomotive has a cab view loaded and anything else they need.
            cars = Cars;
            if (PlayerCar != null && cars.ContainsKey(PlayerCar))
                cars[PlayerCar].LoadForPlayer();
        }

        [CallOnThread("Loader")]
        internal void Mark()
        {
            var cars = Cars;
            foreach (var car in cars.Values)
            {
                car.Mark();
                car.lightDrawer?.Mark();
                if (Viewer.LoaderProcess.CancellationToken.IsCancellationRequested) break;
            }
            CABTextureManager.Mark(Viewer);
        }

        [CallOnThread("Updater")]
        public TrainCarViewer GetViewer(TrainCar car)
        {
            var cars = Cars;
            if (cars.ContainsKey(car))
                return cars[car];
            var newCars = new Dictionary<TrainCar, TrainCarViewer>(cars);
            newCars.Add(car, LoadCar(car));
            // This will actually race against the loader's Load() call above, but that's okay since the TrainCar
            // we're given here is always the player's locomotive - specifically included in LoadPrep() below.
            Cars = newCars;
            return newCars[car];
        }

        long LastLoadPrepTicks;
        int LastTrainCount = -1;

        [CallOnThread("Updater")]
        public void LoadPrep()
        {
            var playerLoco = Viewer.Simulator.PlayerLocomotive;
            var trains = Viewer.Simulator.Trains;
#if ANDROID
            long nowTicks = Environment.TickCount64;
            if (VisibleCars.Count > 0
                && ReferenceEquals(PlayerCar, playerLoco)
                && LastTrainCount == trains.Count
                && (nowTicks - LastLoadPrepTicks) < 250)
                return;
            LastLoadPrepTicks = nowTicks;
            LastTrainCount = trains.Count;
#endif
            var visibleCars = new List<TrainCar>(VisibleCars.Count > 0 ? VisibleCars.Count : 16);
            var removeDistance = Viewer.Settings.ViewingDistance * (AndroidCullDistantTrainDetails ? 1.1f : 1.5f);
            visibleCars.Add(Viewer.PlayerLocomotive);
            foreach (var train in trains)
                foreach (var car in train.Cars)
                    if (WorldLocation.ApproximateDistance(Viewer.Camera.CameraWorldLocation, car.WorldPosition.WorldLocation) < removeDistance && car != Viewer.PlayerLocomotive)
                        visibleCars.Add(car);
            VisibleCars = visibleCars;
            PlayerCar = playerLoco;
        }

        [CallOnThread("Updater")]
        public void PrepareFrame(RenderFrame frame, ElapsedTime elapsedTime)
        {
#if ANDROID
            // P1: one diagnostic frame every ~5 seconds. On all other frames this is a
            // single TickCount64 subtraction and compare (zero allocation).
            long trainDiagNowTicks = Environment.TickCount64;
            bool trainDiagTick = trainDiagNowTicks - _lastTrainDiagTicks >= 5000;
            if (trainDiagTick)
            {
                _lastTrainDiagTicks = trainDiagNowTicks;
                _trainDiagSubmitted = _trainDiagEmitted = _trainDiagCulledFov = _trainDiagCulledZero = 0;
                _trainDiagSamples.Clear();
            }
            AndroidTrainDiagActive = trainDiagTick;
            try
            {
            var cars = Cars;
            // Body primitives perform their own bounds, distance and FOV checks.
            // Keep submitting distant cars so short-distance detail optimizations
            // can never remove an entire wagon or its shadow.
            foreach (var car in cars.Values)
            {
                car.PrepareFrame(frame, elapsedTime);
            }

            // Do the lights separately for proper alpha sorting
            foreach (var car in cars.Values)
            {
                if (car.Car != PlayerCar)
                {
                    var dTileX = car.Car.WorldPosition.TileX - Viewer.Camera.TileX;
                    var dTileZ = car.Car.WorldPosition.TileZ - Viewer.Camera.TileZ;
                    var mstsLoc = car.Car.WorldPosition.Location + new Vector3(dTileX * 2048, 0, dTileZ * 2048);
                    if (!Viewer.Camera.InFov(mstsLoc, Math.Max(car.Car.CarLengthM, 40f)))
                        continue;
                }
                car.lightDrawer?.PrepareFrame(frame, elapsedTime);
            }
            }
            finally
            {
                AndroidTrainDiagActive = false;
                if (trainDiagTick)
                {
                    try
                    {
                        Console.WriteLine($"TrainDiag: submitted={_trainDiagSubmitted} emitted={_trainDiagEmitted} culledFov={_trainDiagCulledFov} culledZero={_trainDiagCulledZero} samples=[{string.Join("; ", _trainDiagSamples)}]");
                    }
                    catch (Exception diagError)
                    {
                        Console.WriteLine($"TrainDiag error: {diagError.Message}");
                    }
                }
            }
#else
            var cars = Cars;
            foreach (var car in cars.Values)
                car.PrepareFrame(frame, elapsedTime);
            foreach (var car in cars.Values)
            {
                if (car.Car != PlayerCar)
                {
                    var dTileX = car.Car.WorldPosition.TileX - Viewer.Camera.TileX;
                    var dTileZ = car.Car.WorldPosition.TileZ - Viewer.Camera.TileZ;
                    var mstsLoc = car.Car.WorldPosition.Location + new Vector3(dTileX * 2048, 0, dTileZ * 2048);
                    if (!Viewer.Camera.InFov(mstsLoc, Math.Max(car.Car.CarLengthM, 40f)))
                        continue;
                }
                car.lightDrawer?.PrepareFrame(frame, elapsedTime);
            }
#endif
        }

        TrainCarViewer LoadCar(TrainCar car)
        {
            TrainCarViewer carViewer =
                car is MSTSDieselLocomotive ? new MSTSDieselLocomotiveViewer(Viewer, car as MSTSDieselLocomotive) :
                car is MSTSElectricLocomotive ? new MSTSElectricLocomotiveViewer(Viewer, car as MSTSElectricLocomotive) :
                car is MSTSSteamLocomotive ? new MSTSSteamLocomotiveViewer(Viewer, car as MSTSSteamLocomotive) :
                car is MSTSControlTrailerCar ? new MSTSControlTrailerCarViewer(Viewer, car as MSTSControlTrailerCar) :
                car is MSTSLocomotive ? new MSTSLocomotiveViewer(Viewer, car as MSTSLocomotive) :
                car is MSTSWagon ? new MSTSWagonViewer(Viewer, car as MSTSWagon) :
                null;
            if (car.Lights != null) // Don't make a light viewer when there are no lights
                carViewer.lightDrawer = new LightViewer(Viewer, car, carViewer);
            return carViewer;
        }
    }
}
