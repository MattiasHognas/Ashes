// expect: used! 600 302 4738 12 16 2 1059 179 102 5 1000
// The declining helper is used: called once, its result printed before the rest.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (k: Str) -> joinAll("")(xs) + k)

let some (g: Str -> Str) = Some(g)

let wrap (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

let recursive chained (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> chained(i - 1)(h)
            | None -> f

let size (f: Str -> Str) =
    "?"
    |> f
    |> Ashes.Text.byteLength

let recursive older (i: Int) (f: Str -> Str) (before: Str -> Str) =
    if i <= 0
    then before
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> older(i - 1)(h)(f)
            | None -> f

let recursive collected (i: Int) (f: Str -> Str) (acc: List(Str -> Str)) =
    if i <= 0
    then acc
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> collected(i - 1)(h)(h :: acc)
            | None -> acc

let recursive sometimes (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        match f
        |> wrap
        |> some with
            | Some(h) ->
                if i % 2 == 0
                then sometimes(i - 1)(h)
                else sometimes(i - 1)(f)
            | None -> f

let recursive third (i: Int) (f: Str -> Str) (b: Str -> Str) (c: Str -> Str) =
    if i <= 0
    then c
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> third(i - 1)(h)(f)(b)
            | None -> f

let recursive stuck (i: Int) (f: Str -> Str) (first: Str -> Str) =
    if i <= 0
    then first
    else
        match f
        |> wrap
        |> some with
            | Some(h) ->
                stuck(i - 1)(h)(if i == 3
                then h
                else first)
            | None -> f

let recursive measured (i: Int) (f: Str -> Str) (g: Str -> Str) (n: Int) =
    if i <= 0
    then n
    else
        match f
        |> wrap
        |> some with
            | Some(h) ->
                measured(i - 1)(if i % 3 == 0
                then g
                else h)(f)(n + size(g))
            | None -> n

let recursive pairs (i: Int) (f: Str -> Str) (acc: List((Int, Str -> Str))) =
    if i <= 0
    then acc
    else
        match f
        |> wrap
        |> some with
            | Some(h) ->
                pairs(i - 1)(if i % 2 == 0
                then h
                else f)((i, h) :: acc)
            | None -> acc

let recursive sizes (fs: List(Str -> Str)) (n: Int) =
    match fs with
        | [] -> n
        | f :: rest -> sizes(rest)(n * 3 + size(f))

let recursive pairSizes (fs: List((Int, Str -> Str))) (n: Int) =
    match fs with
        | [] -> n
        | (k, f) :: rest -> pairSizes(rest)(n * 3 + size(f) + k)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler" :: acc)

let show (n: Int) = Ashes.Text.fromInt(n)

let a =
    3
    |> mk
    |> older(300)(mk(1))

let b =
    1
    |> mk
    |> sometimes(300)

let c =
    collected(6)(mk(1))([])

let d =
    3
    |> mk
    |> third(7)(mk(1))(mk(2))

let e =
    2
    |> mk
    |> stuck(9)(mk(1))

let early =
    3
    |> mk
    |> older(1)(mk(1))

let g =
    pairs(5)(mk(1))([])

let churned = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + show(size(a)) + " " + show(size(b)) + " " + show(sizes(c)(0)) + " " + show(size(d)) + " " + show(size(e)) + " " + show(size(early)) + " " + show(pairSizes(g)(0)) + " " + show(measured(20)(mk(1))(mk(2))(0)) + " " + show(1
|> mk
|> chained(50)
|> size) + " " + show(sizes(collected(0)(mk(1))([]))(5)) + " " + show(churned))
