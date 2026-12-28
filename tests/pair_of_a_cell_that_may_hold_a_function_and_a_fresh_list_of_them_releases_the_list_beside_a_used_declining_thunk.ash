// expect: used! 1 1 3 1 11 2 2 5 2 26 3 3 6 3 45 4 4 7 4 68 5 5 9 5 95 6 6 11 6 126 126 9
// A pair of a cell whose type has a function field, or holds such a type, and a fresh list of
// such cells: handed on by a loop, of three parts, over parts matched out of the parameter,
// answered by a function and put in a list. The cell was refused beside a counted element, so the
// pair stayed in the arena and the list kept a reference nothing released.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

type Outer =
    | Outer(R, Int)
    | Leaf(Str)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Jobs(churn(2)([])) :: Fn(given (x) -> x + n) :: Name(Ashes.Text.fromInt(n)) :: acc)

let recursive replaced i n last sum =
    if i == n
    then sum
    else
        replaced(i + 1)(n)((Name("k"), cells(2)([])))(sum + weight(match last with
            | (r, _) -> r))

let recursive threeParts i n last sum =
    if i == n
    then sum
    else
        threeParts(i + 1)(n)((i
        |> Ashes.Text.fromInt
        |> Name, churn(2)([]), cells(2)([])))(sum + 1)

let recursive matchedOn i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, h :: t) ->
                let w = (h, t)
                in matchedOn(i + 1)(n)(w)(sum + weight(r))
            | _ -> sum

let recursive deeper i n last sum =
    if i == n
    then sum
    else deeper(i + 1)(n)((Outer(Name("k"))(i), cells(2)([])))(sum + 1)

let pairOf i = (Name("k"), cells(i)([]))

let recursive collect i acc =
    if i == 0
    then acc
    else
        collect(i - 1)(pairOf(i) :: (Fn(given (x) -> x + i), cells(2)([])) :: acc)

let recursive sum xs acc =
    match xs with
        | [] -> acc
        | (r, js) :: rest -> sum(rest)(acc + weight(r) + Ashes.Collection.List.length(js))

let recursive rounds k mine acc =
    if k == 0
    then acc
    else
        rounds(k - 1)(mine)(replaced(0)(k)((Name("a"), []))(0) :: threeParts(0)(k)((Name("a"), [], []))(0) :: matchedOn(0)(k)((Name("abc"), mine))(0) :: deeper(0)(k)((Leaf("a"), []))(0) :: sum(collect(k)([]))(0) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let mine = cells(3)([])

let kept = collect(6)([])

let answers = rounds(6)(mine)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(sum(kept)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(mine)))
