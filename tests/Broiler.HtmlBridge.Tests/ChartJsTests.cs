using System.Text.Json;

using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Bar charts of Chart.js 4.4.6, drawn by the library as it is published.
/// </summary>
/// <remarks>
/// <para>
/// <b>No chart appeared.</b> The library calls <c>setLineDash</c> for each line of the grid, which the context did not
/// have, and stopped there. A bar with a border needs <c>clip</c> and <c>fill('evenodd')</c> besides.
/// </para>
/// <para>
/// All charts are on one page, as the engine takes some ten seconds to compile what the first of them runs. What is
/// expected of each was measured in Chromium 159, over the same page.
/// </para>
/// </remarks>
public class ChartJsTests(ChartJsTests.ChartPage page) : IClassFixture<ChartJsTests.ChartPage>
{
    public sealed class ChartPage
    {
        // Each chart has three bars, for 3, 6 and 9, and says where it has drawn what: of each bar the colors in its middle,
        // at its left edge and a little above it. The first is laid out and animated as a chart is unless it is told not to.
        private const string Script = """
            var said = {};
            function say(name, what) { said[name] = what; document.getElementById('out').textContent = JSON.stringify(said); }
            function draw(name, dataset, options, tell) {
              var canvas = document.getElementById(name), ctx = canvas.getContext('2d');
              function px(x, y) { return [].join.call(ctx.getImageData(Math.round(x), Math.round(y), 1, 1).data, ','); }
              function bars(chart) {
                return chart.getDatasetMeta(0).data.map(function (bar) {
                  var middle = (bar.y + bar.base) / 2;
                  return [px(bar.x, middle), px(bar.x - bar.width / 2 + 1, middle), px(bar.x, bar.y - 4)].join(' ');
                }).filter(function (colors, i, all) { return all.indexOf(colors) === i; }).join(' | ');
              }
              dataset.data = [3, 6, 9];
              return new Chart(ctx, { type: 'bar', data: { labels: ['a', 'b', 'c'], datasets: [dataset] }, options: options(function (chart) {
                say(name, tell ? tell(chart, ctx) : canvas.width + 'x' + canvas.height + ' ' + bars(chart));
              }) });
            }
            function still(more) {
              return function (done) {
                return Object.assign({ responsive: false, animation: false }, more);
              };
            }
            draw('default', { backgroundColor: '#3366cc' }, function (done) {
              return { animation: { duration: 20, onComplete: function () { done(this); } } };
            });
            function drawStill(name, dataset, more, tell) {
              var done; var chart = draw(name, dataset, function (d) { done = d; return still(more)(d); }, tell); done(chart);
            }
            drawStill('border', { backgroundColor: 'rgba(0, 0, 255, .5)', borderColor: '#cc0000', borderWidth: 3 });
            drawStill('round', { backgroundColor: '#3366cc', borderRadius: 8 }, {}, function (chart, ctx) {
              return chart.getDatasetMeta(0).data.map(function (bar) {
                var left = bar.x - bar.width / 2;
                return [[left + 1, bar.y + 1], [left + 4, bar.y + 4], [left + 1, bar.base - 2]].map(function (p) {
                  return ctx.getImageData(Math.round(p[0]), Math.round(p[1]), 1, 1).data[3] > 128 ? 1 : 0;
                }).join('');
              }).join(' ');
            });
            drawStill('dashed', { backgroundColor: '#3366cc' }, { scales: { x: { display: false }, y: { ticks: { stepSize: 3 }, border: { dash: [6, 4] }, grid: { color: '#00aa00' } } } }, function (chart, ctx) {
              var y = Math.floor(chart.scales.y.getPixelForValue(6)), runs = [];
              var line = ctx.getImageData(Math.ceil(chart.chartArea.left), y, 60, 1).data;
              for (var i = 0; i < line.length; i += 4) {
                var on = line[i + 3] >= 128;
                if (runs.length && runs[runs.length - 1].on === on) runs[runs.length - 1].length++; else runs.push({ on: on, length: 1 });
              }
              return runs.slice(1, 7).map(function (run) { return (run.on ? '#' : '.') + run.length; }).filter(function (run, i, all) { return all.indexOf(run) === i; }).sort().join(' ');
            });
            drawStill('pattern', { backgroundColor: (function () {
              var tile = document.createElement('canvas'), ctx = tile.getContext('2d'); tile.width = tile.height = 4;
              ctx.fillStyle = '#00aa00'; ctx.fillRect(0, 0, 4, 4); return ctx.createPattern(tile, 'repeat');
            })() });
            """;

        private const string Body =
            "<div id=\"box\" style=\"position:relative;width:400px;height:200px\"><canvas id=\"default\"></canvas></div>" +
            "<canvas id=\"border\" width=\"400\" height=\"200\"></canvas><canvas id=\"round\" width=\"400\" height=\"200\"></canvas>" +
            "<canvas id=\"dashed\" width=\"400\" height=\"200\"></canvas><canvas id=\"pattern\" width=\"400\" height=\"200\"></canvas>";

        public ChartPage()
        {
            using var library = new StreamReader(typeof(ChartPage).Assembly.GetManifestResourceStream("chart.umd.js")!);
            var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
            {
                LayoutViewFactory = () => new DeclaredFrameLayoutView(ComponentPage.Boxes("box 0,0,400,200 default 0,0,400,200")),
            }));
            using var session = engine.ExecuteInteractive([library.ReadToEnd(), Script], [],
                $"<!DOCTYPE html><html><body>{Body}<div id=\"out\">{{}}</div></body></html>", "https://example.test/charts");
            Said = JsonSerializer.Deserialize<Dictionary<string, string>>(PageProbe.OutOf(session!.SettleLoadWindow(), decode: true))!;
        }

        public Dictionary<string, string> Said { get; }
    }

    [Theory]
    [InlineData("default", "400x200 51,102,204,255 51,102,204,255 0,0,0,0")]
    [InlineData("border", "400x200 0,0,255,128 204,0,0,255 0,0,0,0")]
    [InlineData("round", "011 011 011")]
    [InlineData("dashed", "#6 .4")]
    [InlineData("pattern", "400x200 0,170,0,255 0,170,0,255 0,0,0,0")]
    public void AChartDrawsItsBars(string chart, string expected) =>
        Assert.Equal(expected, page.Said.GetValueOrDefault(chart));
}
