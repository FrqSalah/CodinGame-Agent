// Starting bot — Mad Pod Racing, Gold and Legend leagues (two pods per player).
// Pod 0: runner. Pod 1: blocker, which stands in front of the best opposing pod.
// Deliberately simple starting point: the improvement loop makes it evolve.
#pragma GCC optimize("O2")
#include <bits/stdc++.h>
using namespace std;

struct Vec {
    double x = 0, y = 0;
};
static Vec operator+(Vec a, Vec b) { return {a.x + b.x, a.y + b.y}; }
static Vec operator-(Vec a, Vec b) { return {a.x - b.x, a.y - b.y}; }
static Vec operator*(Vec a, double k) { return {a.x * k, a.y * k}; }
static double norm(Vec a) { return hypot(a.x, a.y); }

struct Pod {
    Vec p, v;
    double angle = -1;  // degrees; -1 on the first turn
    int next = 1;
    int passed = 0;     // checkpoints passed since the start
};

static int laps, cpCount;
static vector<Vec> cps;

// Signed gap, in degrees, between the pod's facing and the direction of a point.
static double turnNeeded(const Pod& pod, Vec target) {
    if (pod.angle < 0) return 0;  // first turn: free rotation
    double want = atan2(target.y - pod.p.y, target.x - pod.p.x) * 180.0 / M_PI;
    double d = fmod(want - pod.angle + 540.0, 360.0) - 180.0;
    return d;
}

static double progress(const Pod& pod) {
    return pod.passed * 100000.0 - norm(cps[pod.next] - pod.p);
}

// Will the two pods touch next turn, hard enough for a shield to help?
static bool hardHit(const Pod& a, const Pod& b, double minSpeed) {
    Vec na = a.p + a.v, nb = b.p + b.v;
    return norm(na - nb) < 850 && norm(a.v - b.v) > minSpeed;
}

static int thrustFor(double turn, double distToTarget) {
    double a = fabs(turn);
    if (a >= 90) return 0;
    double t = a < 30 ? 100 : 100 * (90 - a) / 60;
    if (distToTarget < 1200) t *= max(0.5, distToTarget / 1200);
    return clamp((int)t, 0, 100);
}

int main() {
    cin >> laps >> cpCount;
    cps.resize(cpCount);
    for (auto& c : cps) cin >> c.x >> c.y;

    Pod mine[2], theirs[2];
    bool boostUsed = false;
    int turn = 0;

    while (true) {
        for (int i = 0; i < 4; i++) {
            Pod& pod = i < 2 ? mine[i] : theirs[i - 2];
            int x, y, vx, vy, angle, next;
            if (!(cin >> x >> y >> vx >> vy >> angle >> next)) return 0;
            if (turn > 0 && next != pod.next) pod.passed++;
            pod.p = {(double)x, (double)y};
            pod.v = {(double)vx, (double)vy};
            pod.angle = angle;
            pod.next = next;
        }

        // --- Runner ---
        Pod& run = mine[0];
        Vec cp = cps[run.next];
        double dist = norm(cp - run.p);
        Vec target = cp - run.v * 3.0;
        // Flying arrival: aim at the next checkpoint already, to carry the turn.
        if (dist < norm(run.v) * 3.0) target = cps[(run.next + 1) % cpCount] - run.v * 3.0;
        double t = turnNeeded(run, target);
        string runCmd;
        bool hit = hardHit(run, theirs[0], 450) || hardHit(run, theirs[1], 450);
        if (turn > 0 && hit) runCmd = "SHIELD";
        else if (!boostUsed && turn > 0 && fabs(t) < 5 && dist > 5000) {
            runCmd = "BOOST";
            boostUsed = true;
        } else runCmd = to_string(thrustFor(t, dist));
        cout << (int)target.x << " " << (int)target.y << " " << runCmd << endl;

        // --- Blocker: stand in the path of the best opposing pod ---
        Pod& block = mine[1];
        const Pod& leader = progress(theirs[0]) >= progress(theirs[1]) ? theirs[0] : theirs[1];
        Vec aim;
        if (norm(leader.p - block.p) < 2000) aim = leader.p + leader.v * 2.0;  // intercept
        else aim = cps[leader.next];                                            // wait for it
        Vec btarget = aim - block.v * 2.0;
        double bt = turnNeeded(block, btarget);
        string blockCmd;
        if (turn > 0 && hardHit(block, leader, 350)) blockCmd = "SHIELD";
        else {
            int th = thrustFor(bt, 5000);
            if (norm(cps[leader.next] - block.p) < 800 && norm(leader.p - block.p) > 3000) th = 0;  // already in place
            blockCmd = to_string(th);
        }
        cout << (int)btarget.x << " " << (int)btarget.y << " " << blockCmd << endl;

        turn++;
    }
}
