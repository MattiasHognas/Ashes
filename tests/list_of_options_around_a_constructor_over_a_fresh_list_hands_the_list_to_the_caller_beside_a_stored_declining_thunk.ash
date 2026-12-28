// expect: used! 4 21 39 25833 450000
// A function returns `[Some(Cell(churn(n)([])))]` where `Cell(List(Str))` stands beside
// `Fn(Int -> Int)`, a closure type the stored thunks decline: the cells are arena cells and the
// fresh list waits in an owned slot. The same in a pair, under two options, with two such cells,
// through a second function, in a loop's accumulator, read after 1,000 further allocations and
// thrown away by the caller.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let size h =
    match h with
        | Cell(js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(1)

let sizeO o =
    match o with
        | Some(h) -> size(h)
        | None -> 0

let sizeOO o =
    match o with
        | Some(inner) -> sizeO(inner)
        | None -> 0

let recursive sizes os sum =
    match os with
        | [] -> sum
        | o :: rest -> sizes(rest)(sum + sizeO(o))

let noise k =
    []
    |> churn(k)
    |> Ashes.Collection.List.length

let inList n =
    [[]
    |> churn(n)
    |> Cell
    |> Some]

let inPair n =
    (n, []
    |> churn(n)
    |> Cell
    |> Some)

let underTwo n =
    [[]
    |> churn(n)
    |> Cell
    |> Some
    |> Some]

let two n =
    [[]
    |> churn(n)
    |> Cell
    |> Some, None, []
    |> churn(n + 1)
    |> Cell
    |> Some]

let withFunction n =
    [Some(Fn(given (k) -> k + n)), []
    |> churn(n)
    |> Cell
    |> Some]

let through n = inList(n + 1)

let recursive gathered i acc =
    if i <= 0
    then acc
    else
        gathered(i - 1)(sizes(two(i % 3))(0) + sizes(through(i % 2))(0) + acc)

let late n =
    (let made = two(n)
    in
        if noise(1000) < 0
        then 0
        else sizes(made)(0))

let discarded n =
    (let unused = inList(n)
    in noise(n))

let pairSize p =
    match p with
        | (k, o) -> k + sizeO(o)

let underTwoSize os =
    match os with
        | o :: _ -> sizeOO(o)
        | [] -> 0

let run n =
    sizes(inList(n % 4))(0) + pairSize(inPair(n % 3)) + underTwoSize(underTwo(n % 5)) + sizes(two(n % 4))(0) + sizes(withFunction(n % 3))(0) + sizes(through(n % 4))(0) + gathered(n % 3)(0) + late(n % 4) + discarded(n % 4)

let recursive rounds n sum =
    if n <= 0
    then sum
    else rounds(n - 1)(sum + run(n))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(run(0)) + " " + Ashes.Text.fromInt(run(1)) + " " + Ashes.Text.fromInt(run(2)) + " " + Ashes.Text.fromInt(rounds(1000)(0)) + " " + Ashes.Text.fromInt(gathered(100000)(0)))
