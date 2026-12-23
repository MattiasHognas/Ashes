// expect: used! 168760 91322 5 | 168760 91322 5 1000
// A loop ends in one of two exits, each building the result in place: one stores the loop parameter
// carried through the rounds, the other a value of the round. The same with tuples of closure
// parameters, where one exit answers a tuple also handed to the next round. 0 to 8 rounds, results
// kept in a list, read twice after 1,000 further allocations.
// Beside a declining thunk that data keeps.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Holder =
    | Cell(List(Str))
    | Apply(Int -> Int)

type Outcome =
    | Outcome(List(Holder), List(Str))

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let recursive carried (i: Int) (n: Int) last =
    if i == n
    then Outcome([last])([])
    else
        let names = build(2)([])
        in
            let next = Cell(names)
            in
                if i == 3
                then Outcome([])(names)
                else carried(i + 1)(n)(next)

let recursive rotated (n: Int) (a: Int -> Int) (b: Int -> Int) (c: Int -> Int) =
    (let t =
        let d = mk(n % 3)
        in (b, d)
    in
        if n <= 0
        then t
        else
            if n == 7
            then (c, a)
            else rotated(n - 1)(b)(c)(a))

let recursive handedOn (n: Int) (a: Int -> Int) (b: Int -> Int) (p: (Int -> Int, Int -> Int)) =
    (let t = (a, b)
    in
        if n <= 0
        then p
        else
            if n == 3
            then (b, b)
            else
                if n == 5
                then t
                else
                    handedOn(n - 1)(b)(mk(n))(t))

let sum p =
    match p with
        | (f, g) -> f(1) * 10 + g(1)

let holderSize h =
    match h with
        | Cell(xs) -> Ashes.Collection.List.length(xs)
        | Apply(f) -> f(1)

let recursive holders hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> holders(rest)(acc + holderSize(h))

let outcomeSize o =
    match o with
        | Outcome(hs, names) -> holders(hs)(0) * 10 + Ashes.Collection.List.length(names)

let shared = mk(4)

let recursive keepPairs (i: Int) acc =
    if i <= 0
    then acc
    else
        keepPairs(i - 1)(rotated(i % 9)(mk(1))(shared)(mk(2)) :: handedOn(i % 8)(shared)(mk(2))((mk(3), shared)) :: acc)

let recursive keepOutcomes (i: Int) acc =
    if i <= 0
    then acc
    else
        keepOutcomes(i - 1)(carried(0)(i % 6)([]
        |> build(3)
        |> Cell) :: carried(0)(i % 3)(Apply(shared)) :: acc)

let recursive totalPairs ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> totalPairs(rest)(acc + sum(p))

let recursive totalOutcomes os (acc: Int) =
    match os with
        | [] -> acc
        | o :: rest -> totalOutcomes(rest)(acc + outcomeSize(o))

let pairs = keepPairs(2000)([])

let outcomes = keepOutcomes(2000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(totalPairs(pairs)(0)) + " " + Ashes.Text.fromInt(totalOutcomes(outcomes)(0)) + " " + Ashes.Text.fromInt(shared(1))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
