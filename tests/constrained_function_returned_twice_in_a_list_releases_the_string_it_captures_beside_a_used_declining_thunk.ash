// expect: used! 2ww1% 4vv2% 2xx1%6yy1% 5 0 14 28 3066690 8ww9% 2893
// A constrained function over a captured string returned twice or more in a list written out, alone,
// in a tuple and in `Some`: the list is longer than the one string the function owns, so its copy
// was declined and the string kept. Each element applied, over 0, 1, 2 and 100,000 rounds, with a
// list kept across further allocations. A list built one cell per call is still returned as it is. Beside a used declining thunk.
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

let tagOf (n: Int) = Ashes.Text.fromInt(n) + "%"

let makeTwo (n: Int) =
    (let tag = tagOf(n)
    in
        let two x y = (x + x, y + y, tag)
        in [two, two])

let makeThree (n: Int) =
    (let tag = tagOf(n)
    in
        let two x y = (x + x, y + y, tag)
        in Some([two, two, two]))

let shown p =
    match p with
        | (a, b, t) -> Ashes.Text.fromInt(a) + b + t

let first (n: Int) =
    match makeTwo(n) with
        | f :: _ ->
            "w"
            |> f(n)
            |> shown
        | [] -> ""

let second (n: Int) =
    match makeTwo(n) with
        | _ :: g :: _ ->
            "v"
            |> g(n)
            |> shown
        | _ -> ""

let firstAndThird (n: Int) =
    match makeThree(n) with
        | Some(f :: _ :: h :: _) ->
            shown(f(n)("x")) + shown(h(n + 2)("y"))
        | _ -> ""

let recursive adders (n: Int) =
    if n == 0
    then []
    else
        let tag = tagOf(n)
        in
            (given (x: Int) -> x + Ashes.Text.byteLength(tag)) :: adders(n - 1)

let recursive applyAll fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            acc
            |> f
            |> applyAll(rest)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(first(n)) + Ashes.Text.byteLength(second(n)) + 4)

let kept = makeTwo(9)

let noise = churn(1000)([])

let last =
    match kept with
        | _ :: g :: [] ->
            "w"
            |> g(4)
            |> shown
        | _ -> ""

Ashes.IO.print(usedThunk(0) + " " + first(1) + " " + second(2) + " " + firstAndThird(1) + " " + Ashes.Text.fromInt(applyAll(adders(2))(1)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)) + " " + last + " " + Ashes.Text.fromInt(sumLen(noise)))
