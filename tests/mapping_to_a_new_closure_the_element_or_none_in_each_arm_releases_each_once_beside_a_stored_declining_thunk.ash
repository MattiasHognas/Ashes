// expect: 1+,2+,3+,-,5+,6+,7+,-,9+,-,-,1+p1+,2+p2+,3+p3+,none-,5+p5+,6+p6+,7+p7+,none-,9+p9+,none-,none-,1g,2g,3,n,5g,6g,7g,n,9g,10g,11g,1p1,2p2,33,none-,5p5,6p6,7p7,none-,9p9,10p10,11p11,1,2,3,-,5,6,7,-,9,10,11, 10589used!
// The arms of a match in front of the map's own call answer a new closure, one a let named, the
// element itself or None, bare, in Some or in a pair. The first arm (None) is lowered before the type
// of the element is known. Short fresh lists a hundred times; the source is read again at the end.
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

let mk (t: Str) =
    given (u: Unit) -> t

let recursive late (xs: List(Maybe(Unit -> Str))) =
    match xs with
        | [] -> []
        | e :: rest ->
            (match e with
                | None -> None
                | Some(f) ->
                    if Ashes.Text.length(f(Unit)) == 2
                    then None
                    else
                        let g =
                            given (u: Unit) -> f(u) + "+"
                        in Some(g)) :: late(rest)

let recursive pairs (xs: List(Maybe(Unit -> Str))) =
    match xs with
        | [] -> []
        | e :: rest ->
            (match e with
                | None -> ("none", None)
                | Some(f) ->
                    let t = f(Unit)
                    in
                        if t == "3"
                        then (t, e)
                        else
                            (t + "p", t
                            |> mk
                            |> Some)) :: pairs(rest)

let recursive pick (xs: List(Maybe(Unit -> Str))) =
    match xs with
        | [] -> []
        | e :: rest ->
            (match e with
                | None -> mk("n")
                | Some(f) ->
                    let g = mk(f(Unit) + "g")
                    in
                        if f(Unit) == "3"
                        then f
                        else g) :: pick(rest)

let recursive src (n: Int) (acc: List(Maybe(Unit -> Str))) =
    if n <= 0
    then acc
    else
        src(n - 1)((if n % 4 == 0
        then None
        else
            n
            |> Ashes.Text.fromInt
            |> mk
            |> Some) :: acc)

let recursive s1 (xs: List(Maybe(Unit -> Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | None :: rest -> s1(rest)(acc + "-,")
        | Some(f) :: rest -> s1(rest)(acc + f(Unit) + ",")

let recursive s2 (xs: List((Str, Maybe(Unit -> Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (t, None) :: rest -> s2(rest)(acc + t + "-,")
        | (t, Some(f)) :: rest -> s2(rest)(acc + t + f(Unit) + ",")

let recursive s3 (xs: List(Unit -> Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | f :: rest -> s3(rest)(acc + f(Unit) + ",")

let once (n: Int) =
    (let xs = src(n)([])
    in
        let l = late(xs)
        in
            let p = pairs(l)
            in
                s1(l)("") + s2(p)("") + s3(pick(xs))("") + s2(pairs(xs))("") + s1(xs)(""))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 13)))

Ashes.IO.print(once(11) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
