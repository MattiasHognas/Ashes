// expect: used! 1 1 1 9 12 0 2 2 2 9 12 300 3 3 3 12 15 606 4 4 4 18 21 906 5 5 5 18 21 6 6 6 6 21 24 306 7 7 7 27 30 612 8 8 8 27 30 912 9
// A loop hands on a pair of a part it never reads, whose type it therefore never learns, and a
// fresh list of cells that may hold a function. Such a pair stays in the arena and its list had
// no owner, so every turn left one behind. The list of the turn before is released at the self
// call: through a let, in the call, with the list read first, and kept while an accumulator or
// the answer holds the pair.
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

let recursive named i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (r, cells(2)([]))
                in named(i + 1)(n)(w)(sum + 1)

let recursive inCall i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) -> inCall(i + 1)(n)((r, cells(2)([])))(sum + 1)

let recursive readsList i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, js) ->
                let w = (r, cells(i % 3)([]))
                in readsList(i + 1)(n)(w)(sum + Ashes.Collection.List.length(js))

let recursive kept i n last acc =
    if i == n
    then (last, acc)
    else
        match last with
            | (r, _) ->
                let w = (r, cells(i % 4)([]))
                in
                    if i % 2 == 0
                    then kept(i + 1)(n)(w)(w :: acc)
                    else kept(i + 1)(n)(w)(acc)

let recursive sum xs acc =
    match xs with
        | [] -> acc
        | (_, js) :: rest -> sum(rest)(acc + Ashes.Collection.List.length(js))

let out n =
    match kept(0)(n)((1, cells(2)([])))([]) with
        | ((_, js), acc) -> Ashes.Collection.List.length(js) * 100 + sum(acc)(0)

let recursive rounds k mine acc =
    if k == 0
    then acc
    else rounds(k - 1)(mine)(named(0)(k)((1, mine))(0) :: named(0)(k)(("abc", mine))(0) :: inCall(0)(k)((Name("a"), mine))(0) :: readsList(0)(k)((k, mine))(0) :: readsList(1)(k + 3)((Ashes.Text.fromInt(k), cells(1)([])))(0) :: out(k) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let mine = cells(3)([])

let answers = rounds(8)(mine)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(mine)))
