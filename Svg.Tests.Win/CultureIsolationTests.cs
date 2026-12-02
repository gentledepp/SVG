using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Threading;
using NUnit.Framework;
using Shouldly;
using Svg.Converters;
using Svg.Interfaces;
using Svg.Pathing;

namespace Svg.Tests.Win
{
    /// <summary>
    /// Parsing and writing SVGs must never change the process-wide default culture or the culture of the
    /// calling thread - other threads (e.g. a report generator running next to the plan renderer) would
    /// otherwise format numbers with a different decimal separator for a moment.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class CultureIsolationTests
    {
        private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

        private CultureInfo _oldDefaultCulture;
        private ConcurrentQueue<Exception> _threadErrors;

        [SetUp]
        public void SetUp()
        {
            SvgPlatform.Init();
            _threadErrors = new ConcurrentQueue<Exception>();
            _oldDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
            CultureInfo.DefaultThreadCurrentCulture = German;
        }

        [TearDown]
        public void TearDown()
        {
            CultureInfo.DefaultThreadCurrentCulture = _oldDefaultCulture;
        }

        [Test]
        public void ParsingAndWriting_DoesNotChangeTheCultureSeenByOtherThreads()
        {
            var changes = new ConcurrentQueue<string>();
            var done = 0;
            var samples = 0;
            using var observing = new ManualResetEventSlim();

            var observer = StartThread(() =>
            {
                try
                {
                    while (Volatile.Read(ref done) == 0)
                    {
                        samples++;
                        var defaultCulture = CultureInfo.DefaultThreadCurrentCulture?.Name ?? "<null>";
                        var currentCulture = CultureInfo.CurrentCulture.Name;
                        var number = 1.5.ToString();
                        if (defaultCulture != "de-DE" || currentCulture != "de-DE" || number != "1,5")
                            changes.Enqueue($"default={defaultCulture} current={currentCulture} 1.5={number}");
                        observing.Set();
                    }
                }
                finally
                {
                    observing.Set();
                }
            });

            var worker = StartThread(() =>
            {
                try
                {
                    // start only once the observer is sampling, so it watches the whole run
                    observing.Wait();
                    for (var i = 0; i < 2000; i++)
                    {
                        var doc = SvgDocument.FromSvg<SvgDocument>(SampleSvg);
                        doc.GetXML();
                        using var ms = new MemoryStream();
                        doc.Write(ms);
                    }
                }
                finally
                {
                    Volatile.Write(ref done, 1);
                }
            });

            JoinAll(worker, observer);

            samples.ShouldBeGreaterThan(0);
            changes.ShouldBeEmpty();
        }

        [Test]
        public void ParsingColoursOnManyThreads_LeavesTheDefaultCultureUnchanged()
        {
            var converter = new SvgColourConverter();
            var wrongAlphas = 0;
            var threads = new Thread[8];
            for (var t = 0; t < threads.Length; t++)
            {
                threads[t] = StartThread(() =>
                {
                    for (var i = 0; i < 5000; i++)
                    {
                        var colour = (Color)converter.ConvertFromString("rgba(255, 0, 0, 0.5)", typeof(Color), null);
                        if (colour.A != 127)
                            Interlocked.Increment(ref wrongAlphas);
                    }
                });
            }

            JoinAll(threads);

            CultureInfo.DefaultThreadCurrentCulture.ShouldBe(German);
            wrongAlphas.ShouldBe(0);
        }

        [Test]
        [SetCulture("fr-FR")]
        public void WritingPathData_DoesNotTouchTheDefaultOrTheThreadCulture()
        {
            var probe = new CultureProbeSegment();
            var segments = new SvgPathSegmentList { probe };

            new SvgPathBuilder().ConvertToString(segments);

            probe.DefaultCultureDuringWrite.ShouldBe("de-DE");
            probe.ThreadCultureDuringWrite.ShouldBe("fr-FR");
            CultureInfo.DefaultThreadCurrentCulture.ShouldBe(German);
            CultureInfo.CurrentCulture.Name.ShouldBe("fr-FR");
        }

        [Test]
        [SetCulture("fr-FR")]
        public void WritingADocument_DoesNotTouchTheDefaultOrTheThreadCulture()
        {
            var probe = new CultureProbeSegment();
            var doc = new SvgDocument { Children = { new SvgPath { PathData = new SvgPathSegmentList { probe } } } };

            using (var ms = new MemoryStream())
                doc.Write(ms);

            probe.DefaultCultureDuringWrite.ShouldBe("de-DE");
            probe.ThreadCultureDuringWrite.ShouldBe("fr-FR");
            CultureInfo.DefaultThreadCurrentCulture.ShouldBe(German);
            CultureInfo.CurrentCulture.Name.ShouldBe("fr-FR");
        }

        /// <summary>
        /// Starts a thread that does not inherit the test thread's culture (no execution context flow). Exceptions are
        /// collected for <see cref="JoinAll"/> - unhandled, they would terminate the test host.
        /// </summary>
        private Thread StartThread(ThreadStart start)
        {
            using (ExecutionContext.SuppressFlow())
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        start();
                    }
                    catch (Exception e)
                    {
                        _threadErrors.Enqueue(e);
                    }
                }) { IsBackground = true };
                thread.Start();
                return thread;
            }
        }

        private void JoinAll(params Thread[] threads)
        {
            foreach (var thread in threads)
                thread.Join();

            _threadErrors.ShouldBeEmpty();
        }

        private const string SampleSvg = @"
<svg width=""200"" height=""100"" viewBox=""0 0 200.5 100.5"">
  <rect x=""1.5"" y=""2.5"" width=""50.25"" height=""20.75"" fill=""rgba(255, 0, 0, 0.5)"" opacity=""0.75"" />
  <rect x=""10"" y=""10"" width=""5"" height=""5"" fill=""#00FF00"" stroke=""rgb(10.5%, 20%, 30%)"" stroke-width=""1.5"" />
  <path d=""M0 0 A1.5 2.5 30 0 1 10.5 10.5 L20.25 20.75"" fill-opacity=""0.25"" />
</svg>";

        private class CultureProbeSegment : SvgPathSegment
        {
            public string DefaultCultureDuringWrite { get; private set; }
            public string ThreadCultureDuringWrite { get; private set; }

            public override void AddToPath(GraphicsPath graphicsPath)
            {
            }

            public override string ToString()
            {
                DefaultCultureDuringWrite = CultureInfo.DefaultThreadCurrentCulture?.Name ?? "<null>";
                ThreadCultureDuringWrite = CultureInfo.CurrentCulture.Name;
                return "";
            }
        }
    }
}
