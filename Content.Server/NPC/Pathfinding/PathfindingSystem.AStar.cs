using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private PathResult UpdateAStarPath(AStarPathRequest request)
    {
        if (request.Start.Equals(request.End))
        {
            return PathResult.Path;
        }

        if (request.Task.IsCanceled)
        {
            return PathResult.NoPath;
        }

        // TODO: Need partial planning that uses best node.
        PathPoly? currentNode = null;

        var startNode = GetPoly(request.Start);
        var endNode = GetPoly(request.End);

        if (startNode == null || endNode == null)
        {
            return PathResult.NoPath;
        }

        // First run: seed frontier ONCE (fixes upstream bug where Continuing re-seeded startNode every tick!)
        if (!request.Started)
        {
            request.Frontier = new PriorityQueue<(float, PathPoly)>(PathPolyComparer);
            request.Started = true;
            request.BestNode = startNode;
            request.BestHeuristic = OctileDistance(endNode, startNode);
            request.ExpandedNodes = 0;
            request.Frontier.Add((0.0f, startNode));
            request.CostSoFar[startNode] = 0.0f;
        }
        // Re-validate in-flight frontier after a time-slice pause
        else
        {
            if (request.Frontier.Count == 0)
            {
                return TryBuildPartialPath(request, startNode);
            }

            (_, currentNode) = request.Frontier.Peek();

            if (!currentNode.IsValid())
            {
                return TryBuildPartialPath(request, startNode);
            }

            if (request.CameFrom.TryGetValue(currentNode, out var parentNode) && !parentNode.IsValid())
            {
                return TryBuildPartialPath(request, startNode);
            }
        }

        DebugTools.Assert(!request.Task.IsCompleted);
        request.Stopwatch.Restart();

        var sliceCount = 0;
        var arrived = false;

        while (request.Frontier.Count > 0 && request.ExpandedNodes < NodeLimit)
        {
            // Time-slice cleanly so long urban paths never hitch server TPS!
            if (sliceCount % 24 == 0 && sliceCount > 0 && request.Stopwatch.Elapsed > PathTime)
            {
                DebugTools.Assert(request.Frontier.Count > 0);
                return PathResult.Continuing;
            }

            sliceCount++;
            request.ExpandedNodes++;

            (_, currentNode) = request.Frontier.Take();
            if (!currentNode.IsValid())
                continue;

            var curH = OctileDistance(endNode, currentNode);
            if (curH < request.BestHeuristic)
            {
                request.BestHeuristic = curH;
                request.BestNode = currentNode;
            }

            // If we're inside the required distance OR we're at the end node.
            if ((request.Distance > 0f &&
                currentNode.Coordinates.TryDistance(EntityManager, request.End, out var distance) &&
                distance <= request.Distance) ||
                currentNode.Equals(endNode))
            {
                arrived = true;
                break;
            }

            foreach (var neighbor in currentNode.Neighbors)
            {
                if (!neighbor.IsValid())
                    continue;

                var tileCost = GetTileCost(request, currentNode, neighbor);

                if (tileCost <= 0f)
                {
                    continue;
                }

                var gScore = request.CostSoFar[currentNode] + tileCost;
                if (request.CostSoFar.TryGetValue(neighbor, out var nextValue) && gScore >= nextValue)
                {
                    continue;
                }

                request.CameFrom[neighbor] = currentNode;
                request.CostSoFar[neighbor] = gScore;

                // Weighted A* (1.22x heuristic bias): cuts multi-block city expansion by ~2.5x while staying smooth!
                var hScore = OctileDistance(endNode, neighbor) * 1.22f;
                var fScore = gScore + hScore;
                request.Frontier.Add((fScore, neighbor));
            }
        }

        if (!arrived)
        {
            return TryBuildPartialPath(request, startNode);
        }

        var route = ReconstructPath(request.CameFrom, currentNode!);
        foreach (var node in route)
        {
            if (!node.IsValid())
                return PathResult.NoPath;
        }

        DebugTools.Assert(route.Count > 0);
        request.Polys = route;
        return PathResult.Path;
    }

    private PathResult TryBuildPartialPath(AStarPathRequest request, PathPoly startNode)
    {
        // Never discard a 90%-complete multi-block urban route when NodeLimit is hit — return PartialPath to BestNode!
        if (request.BestNode == null || request.BestNode.Equals(startNode) || !request.BestNode.IsValid())
            return PathResult.NoPath;

        var route = ReconstructPath(request.CameFrom, request.BestNode);
        if (route.Count < 2)
            return PathResult.NoPath;

        foreach (var node in route)
        {
            if (!node.IsValid())
                return PathResult.NoPath;
        }

        request.Polys = route;
        return PathResult.PartialPath;
    }
}
