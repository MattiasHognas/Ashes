// expect: v1-long-enough!|v1-long-enough?|v1-long-enough#0|v1-long-enough*|*v1-long-enough|v42-long-enough%|v1-long-enough!|?v1-long-enough|1000
// A self-recursive loop's string parameter, counted because each iteration hands it a call's
// result, is captured by a closure the loop returns: bare, in an option, in a tuple, in a list,
// passed unchanged from the caller, and through a let binding. The loop releases its own
// reference at the exit; every closure runs after 1,000 further allocations.
let mk (n: Int) = "v" + Ashes.Text.fromInt(n) + "-long-enough"

let recursive bare (n: Int) (s: Str) =
    if n == 0
    then
        given (suffix) -> s + suffix
    else
        n
        |> mk
        |> bare(n - 1)

let recursive inSome (n: Int) (s: Str) =
    if n == 0
    then
        Some(given (suffix) -> s + suffix)
    else
        n
        |> mk
        |> inSome(n - 1)

let recursive inTuple (n: Int) (s: Str) =
    if n == 0
    then
        (n, given (suffix) -> s + suffix)
    else
        n
        |> mk
        |> inTuple(n - 1)

let recursive inList (n: Int) (s: Str) =
    if n == 0
    then
        [given (suffix) -> s + suffix, given (suffix) -> suffix + s]
    else
        n
        |> mk
        |> inList(n - 1)

let recursive unchanged (n: Int) (s: Str) =
    if n == 0
    then
        Some(given (suffix) -> s + suffix)
    else unchanged(n - 1)(s)

let recursive letBare (n: Int) (s: Str) =
    if n == 0
    then
        let g =
            given (suffix) -> s + suffix
        in g
    else
        n
        |> mk
        |> letBare(n - 1)

let recursive letSome (n: Int) (s: Str) =
    if n == 0
    then
        let g =
            given (suffix) -> suffix + s
        in Some(g)
    else
        n
        |> mk
        |> letSome(n - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let apply (found: Maybe(Str -> Str)) (suffix: Str) =
    match found with
        | Some(g) -> g(suffix)
        | None -> "none"

let applyAll (gs: List(Str -> Str)) (suffix: Str) =
    Ashes.Collection.List.foldLeft(given (acc) ->
        given (g) -> acc + "|" + g(suffix))("")(gs)

let b = bare(5)("start")

let o = inSome(4)("start")

let t = inTuple(3)("start")

let l = inList(6)("start")

let u =
    42
    |> mk
    |> unchanged(3)

let lb = letBare(3)("start")

let ls = letSome(2)("start")

let churned = churn(1000)([])

match t with
    | (k, g) -> Ashes.IO.print(b("!") + "|" + apply(o)("?") + "|" + g("#") + Ashes.Text.fromInt(k) + applyAll(l)("*") + "|" + apply(u)("%") + "|" + lb("!") + "|" + apply(ls)("?") + "|" + Ashes.Text.fromInt(churned))
