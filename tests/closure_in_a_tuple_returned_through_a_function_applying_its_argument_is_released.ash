// expect: 41 41 41 32 44 0 281 562 28100000 41 82 2893
// A function returning a closure in a tuple beside the list it reads, called through a function that
// returns whatever its argument does: that one cannot say what it returns, so the tuple was
// released by nobody. Through a lambda, a let and `Parallel.both` too, two results kept in a tuple,
// and called directly, where the caller owns the tuple already. Over 0, 1, 2 and 100,000 rounds,
// with results kept across further allocations.
import Ashes.Task.Parallel
type Action =
    | Action(Int -> Int)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let make v =
    (let names = churn(4)([])
    in
        (Action(given (x) -> x + sumLen(names) * 9), names))

let bare v =
    (let names = churn(3)([])
    in
        (given (x) -> x + sumLen(names) * 10, "ab"))

let run f = f(0)

let use p =
    match p with
        | (Action(f), ns) -> f(1) + sumLen(ns)

let useBare p =
    match p with
        | (f, s) -> f(0) + Ashes.Text.byteLength(s)

let viaLet v =
    (let made = make(v)
    in made)

let besideNumber v =
    match Ashes.Task.Parallel.both(make)(given (w) -> 3) with
        | ((Action(f), ns), b) -> f(1) + sumLen(ns) + b

let keepBoth v =
    (let first = run(make)
    in
        let second =
            run(given (w) -> make(w))
        in (first, second))

let useBoth p =
    match p with
        | (a, b) -> use(a) + use(b)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + use(run(make)) + use(run(given (w) -> make(w))) + use(run(viaLet)) + useBare(run(bare)) + useBoth(keepBoth(n)) + use(make(n)) + 3)

let recursive parallelLoop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else parallelLoop(n - 1)(acc + besideNumber(n))

let kept = run(make)

let keptBoth = keepBoth(0)

let noise = churn(1000)([])

let inParallel = parallelLoop(200)(0) / 200

Ashes.IO.print(Ashes.Text.fromInt(make
|> run
|> use) + " " + Ashes.Text.fromInt((given (w) -> make(w))
|> run
|> use) + " " + Ashes.Text.fromInt(viaLet
|> run
|> use) + " " + Ashes.Text.fromInt(bare
|> run
|> useBare) + " " + Ashes.Text.fromInt(inParallel) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + Ashes.Text.fromInt(use(kept)) + " " + Ashes.Text.fromInt(useBoth(keptBoth)) + " " + Ashes.Text.fromInt(sumLen(noise)))
