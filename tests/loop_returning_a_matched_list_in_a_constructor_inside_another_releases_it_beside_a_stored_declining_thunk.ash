// expect: used! 391000 114668 n1n2w2 n1n2n3+m n1d none | 391000 114668 n1n2w2 n1n2n3+m n1d none 1000
// A loop returns a constructor holding another one, which holds a list the loop matched out of its
// list of lists, or a parameter, or both; nested once and twice. Each result has one reference to
// the list, and the list of lists is used again afterwards. No match, the first, the last, and
// 20,000 results kept in a list, read twice after 1,000 further allocations.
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

type Err =
    | Deep(List(Str), Str)
    | Both(List(Str), List(Str))
    | Dup(Str)

type Wrap =
    | Wrap(Err)
    | Bare(Int)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("n" + Ashes.Text.fromInt(i) :: acc)

let recursive join acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> join(acc + x)(rest)

let recursive find m xss want =
    match xss with
        | [] ->
            "none"
            |> Dup
            |> Error
        | xs :: rest ->
            if Ashes.Collection.List.length(xs) == want
            then
                "w" + Ashes.Text.fromInt(want)
                |> Deep(xs)
                |> Error
            else find(m)(rest)(want)

let recursive findBoth m xss want =
    match xss with
        | [] ->
            "none"
            |> Deep(m)
            |> Error
        | xs :: rest ->
            if Ashes.Collection.List.length(xs) == want
            then
                m
                |> Both(xs)
                |> Error
            else findBoth(m)(rest)(want)

let recursive findDeep m xss want =
    match xss with
        | [] -> Error(Bare(want))
        | xs :: rest ->
            if Ashes.Collection.List.length(xs) == want
            then
                "d"
                |> Deep(xs)
                |> Wrap
                |> Error
            else findDeep(m)(rest)(want)

let showErr e =
    match e with
        | Deep(xs, s) -> join("")(xs) + s
        | Both(xs, ys) -> join("")(xs) + "+" + join("")(ys)
        | Dup(s) -> s

let show r =
    match r with
        | Error(e) -> showErr(e)
        | Ok(xs) -> join("")(xs)

let showDeep r =
    match r with
        | Error(Wrap(e)) -> showErr(e)
        | Error(Bare(n)) -> Ashes.Text.fromInt(n)
        | Ok(xs) -> join("")(xs)

let lists = [build(3)([]), build(1)([]), build(2)([])]

let recursive keep i acc =
    if i == 0
    then acc
    else
        keep(i - 1)(find([])(lists)(i % 5) :: findBoth(build(2)([]))(lists)(i % 4) :: find([])([build(2)([]), build(4)([])])(i % 5) :: acc)

let recursive keepDeep i acc =
    if i == 0
    then acc
    else keepDeep(i - 1)(findDeep([])(lists)(i % 5) :: findDeep([])([build(2)([])])(i % 3) :: acc)

let recursive total rs acc =
    match rs with
        | [] -> acc
        | r :: rest ->
            total(rest)(acc + Ashes.Text.length(show(r)))

let recursive totalDeep rs acc =
    match rs with
        | [] -> acc
        | r :: rest ->
            totalDeep(rest)(acc + Ashes.Text.length(showDeep(r)))

let kept = keep(20000)([])

let keptDeep = keepDeep(20000)([])

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let line u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(totalDeep(keptDeep)(0)) + " " + show(find([])(lists)(2)) + " " + show(findBoth(["m"])(lists)(3)) + " " + showDeep(findDeep([])(lists)(1)) + " " + show(find([])(lists)(9))

Ashes.IO.print(usedThunk(0) + " " + line(Unit) + " | " + line(Unit) + " " + Ashes.Text.fromInt(noise))
