// expect: used! 26201 2735 485 1485 23
// A loop whose rebuilt closure parameter stays in the arena leaves through a let bound to a join
// of a call's closure and the parameter (an if, a match, a let of the let, a tuple and a variant
// holding it), and a plain function does the same. The parameter's arm is the arena closure of
// the round before, which borrows what the loop parked: the return keeps those for it. Applied
// at once, through a caller that does not know the loop, kept in a list and read twice after
// 1,000 further allocations; 0 to 3 and 100,000 rounds.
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

let recursive build (i: Int) (acc: List(Int)) =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let same x = x

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + Ashes.Collection.List.length(xs))

let both p x =
    match p with
        | (f, g) -> f(x) + g(x)

let pair f g = (f, g)

type Holder =
    | Held(Int -> Int)

let recursive viaIf (i: Int) (k: Int) (f: Int -> Int) =
    if i <= 0
    then
        let r =
            if k % 2 == 0
            then mk(k % 5)
            else f
        in r
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            viaIf(i - 1)(k)(given (x: Int) -> both(p)(x) - x)

let recursive viaMatch (i: Int) (k: Int) (f: Int -> Int) =
    if i <= 0
    then
        let r =
            match k % 3 with
                | 0 -> mk(k % 5)
                | 1 -> f
                | _ -> mk(1)
        in r
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            viaMatch(i - 1)(k)(given (x: Int) -> both(p)(x) - x)

let recursive nestedLets (i: Int) (k: Int) (f: Int -> Int) =
    if i <= 0
    then
        let r =
            if k % 2 == 0
            then mk(k % 5)
            else f
        in
            let s = r
            in s
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            nestedLets(i - 1)(k)(given (x: Int) -> both(p)(x) - x)

let recursive tupled (i: Int) (k: Int) (f: Int -> Int) =
    if i <= 0
    then
        let r =
            if k % 2 == 0
            then mk(k % 5)
            else f
        in (r, k)
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            tupled(i - 1)(k)(given (x: Int) -> both(p)(x) - x)

let recursive held (i: Int) (k: Int) (f: Int -> Int) =
    if i <= 0
    then
        let r =
            if k % 2 == 0
            then mk(k % 5)
            else f
        in Held(r)
    else
        let p =
            1
            |> mk
            |> same
            |> pair(f)
        in
            held(i - 1)(k)(given (x: Int) -> both(p)(x) - x)

let plain (k: Int) (f: Int -> Int) =
    (let r =
        if k % 2 == 0
        then mk(k % 5)
        else f
    in r)

let first p =
    match p with
        | (g, n) -> g(n)

let open h =
    match h with
        | Held(g) -> g(3)

let through g (i: Int) (k: Int) =
    k % 5
    |> mk
    |> g(i)(k)

let recursive asked (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        asked(n - 1)(acc + viaIf(n % 4)(n)(mk(2))(5) + viaMatch(n % 4)(n)(mk(3))(5) + nestedLets(n % 3)(n)(mk(1))(2) + first(2
        |> mk
        |> tupled(n % 4)(n)) + open(1
        |> mk
        |> held(n % 3)(n)) + plain(n)(mk(2))(1))

let recursive unasked (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        let h = through(viaIf)(n % 4)(n)
        in
            let j = through(viaMatch)(n % 3)(n + 1)
            in
                let l = through(nestedLets)(n % 4)(n)
                in
                    let pad =
                        []
                        |> build(1000)
                        |> Ashes.Collection.List.length
                    in unasked(n - 1)(acc + h(1) + j(2) + l(3) + pad - 1000)

let recursive keeping (n: Int) acc =
    if n <= 0
    then acc
    else
        keeping(n - 1)(viaIf(n % 3)(n)(mk(1)) :: through(viaMatch)(n % 4)(n) :: nestedLets(n % 3)(n)(mk(2)) :: plain(n)(mk(1)) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let kept = keeping(40)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let long =
    viaIf(100000)(2)(mk(1))(1) + viaMatch(100000)(3)(mk(1))(1) + nestedLets(100000)(4)(mk(1))(1) + first(1
    |> mk
    |> tupled(100000)(2)) + open(1
    |> mk
    |> held(100000)(4))

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(asked(200)(0)) + " " + Ashes.Text.fromInt(unasked(200)(0)) + " " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(kept)(noise)) + " " + Ashes.Text.fromInt(long))
