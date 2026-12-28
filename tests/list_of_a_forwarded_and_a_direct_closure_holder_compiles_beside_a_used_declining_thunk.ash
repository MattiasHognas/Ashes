// expect: used! 1111 505 1111 1212 440 0 4040 8080 404000000 1111 2893
// A list written out over one value a forwarding function returned and one its maker returned
// directly, each holding a closure: in a constructor, alone or in a tuple, nested, or bare. The
// program was refused by the compiler, which had no copy of the constructor to make. Also as a
// chain of cells onto a loop's list, over 0, 1, 2 and 100,000 rounds and across further allocations. Beside a used declining thunk.
type Action =
    | Action(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let run f = f(0)

let inTuple v =
    (let names = churn(5)([])
    in
        (Action(given (x) -> x + sumLen(names)), names))

let alone v =
    (let names = churn(4)([])
    in
        Action(given (x) -> x + sumLen(names)))

let bare v =
    (let names = churn(5)([])
    in
        (given (x) -> x + sumLen(names), names))

let nested v =
    (let names = churn(5)([])
    in
        ((Action(given (x) -> x + sumLen(names)), 2), (names, "q")))

let useTuple p =
    match p with
        | (Action(f), ns) -> f(1) + sumLen(ns)

let useAlone a =
    match a with
        | Action(f) -> f(1)

let useBare p =
    match p with
        | (f, ns) -> f(1) + sumLen(ns)

let useNested p =
    match p with
        | ((Action(f), n), (ns, _)) -> f(n) + sumLen(ns)

let tuples v =
    (let r = run(inTuple)
    in
        match [r, inTuple(1)] with
            | a :: b :: _ -> useTuple(a) * 100 + useTuple(b)
            | _ -> 0)

let alones v =
    (let r = run(alone)
    in
        match [r, alone(1)] with
            | a :: b :: _ -> useAlone(a) * 100 + useAlone(b)
            | _ -> 0)

let bares v =
    (let r = run(bare)
    in
        match [r, bare(1)] with
            | a :: b :: _ -> useBare(a) * 100 + useBare(b)
            | _ -> 0)

let nesteds v =
    (let r = run(nested)
    in
        match [r, nested(1)] with
            | a :: b :: _ -> useNested(a) * 100 + useNested(b)
            | _ -> 0)

let recursive pile (n: Int) acc =
    if n == 0
    then acc
    else pile(n - 1)(run(inTuple) :: inTuple(1) :: acc)

let recursive walk ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> walk(rest)(acc + useTuple(p))

let keepPair v =
    (let r = run(inTuple)
    in [r, inTuple(1)])

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + tuples(n) + alones(n) + bares(n) + nesteds(n) + walk(pile(4)([]))(0) + 13)

let kept = keepPair(0)

let noise = churn(1000)([])

let shownKept =
    match kept with
        | a :: b :: _ -> useTuple(a) * 100 + useTuple(b)
        | _ -> 0

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(tuples(0)) + " " + Ashes.Text.fromInt(alones(0)) + " " + Ashes.Text.fromInt(bares(0)) + " " + Ashes.Text.fromInt(nesteds(0)) + " " + Ashes.Text.fromInt(walk(pile(20)([]))(0)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + Ashes.Text.fromInt(shownKept) + " " + Ashes.Text.fromInt(sumLen(noise)))
