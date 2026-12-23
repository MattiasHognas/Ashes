// expect: used! 0 20 40 2250000 20 | 0 20 40 2250000 20 5340 1000
// A loop conses onto its accumulator the record each call returns. The record holds a list of cells,
// some of them around a closure, and stays in the arena; the call hands over the owners it kept
// and the loop keeps a closure it made for the call. The list borrows all of them, so they go to
// the loop's caller with it: 0, 1, 2 and 100,000 records, new closures and a shared one, the list
// handed on by a second function, one record taken out of it, read twice after 1,000 further
// allocations.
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
            in carried(i + 1)(n)(next)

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

let recursive collect (i: Int) acc =
    if i <= 0
    then acc
    else
        collect(i - 1)(carried(0)(i % 4)(i % 5
        |> mk
        |> Apply) :: acc)

let recursive collectShared (i: Int) acc =
    if i <= 0
    then acc
    else collectShared(i - 1)(carried(0)(i % 3)(Apply(shared)) :: acc)

let handedOn (n: Int) = collect(n)([])

let taken (n: Int) =
    match collect(n)([]) with
        | o :: _ -> o
        | [] -> Outcome([])([])

let recursive total os (acc: Int) =
    match os with
        | [] -> acc
        | o :: rest -> total(rest)(acc + outcomeSize(o))

let recursive repeated (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeated(i - 1)(acc + total(handedOn(i % 3))(0) + outcomeSize(taken(i % 3)) + total(collectShared(i % 3)([]))(0))

let none = collect(0)([])

let one = handedOn(1)

let two = collectShared(2)([])

let many = collect(100000)([])

let single = taken(2)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(none)(0)) + " " + Ashes.Text.fromInt(total(one)(0)) + " " + Ashes.Text.fromInt(total(two)(0)) + " " + Ashes.Text.fromInt(total(many)(0)) + " " + Ashes.Text.fromInt(outcomeSize(single))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(repeated(100)(0)) + " " + Ashes.Text.fromInt(noise))
