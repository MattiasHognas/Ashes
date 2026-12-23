// expect: used! 5 5 5 1 4 5 5 3 1 1 1 5 5 5 5 1 4 5 5 3 5 / 5 5 5 1 4 5 5 3 1 1 1 5 5 5 5 
// A loop matches its counted parameter and hands on a let-bound cell built from the names the
// pattern bound: a text, the rest of a list, or both, through another name or a branch. The
// reference taken for the name is released at the back edge by the slot holding it, and the copy
// of the named cell released it a second time: the next turn read a freed text (a crash).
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

let recursive renamed i n last =
    if i == n
    then weight(last)
    else
        match last with
            | Jobs(h :: t) ->
                let w = Name(h)
                in renamed(i + 1)(n)(w)
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> renamed(i + 1)(n)

let recursive split i n last =
    if i == n
    then weight(last)
    else
        match last with
            | Jobs(h :: t) ->
                let w = Two(h)(t)
                in
                    if i % 2 == 0
                    then split(i + 1)(n)(w)
                    else split(i + 1)(n)(Jobs(t))
            | Two(s, js) ->
                let label = s
                in
                    let w = Name(label)
                    in split(i + 1)(n)(w)
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> split(i + 1)(n)

let recursive either i n last =
    if i == n
    then weight(last)
    else
        match last with
            | Jobs(js) ->
                let w = Two("k")(js)
                in
                    let v = w
                    in either(i + 1)(n)(v)
            | Two(s, js) ->
                let w =
                    if i % 2 == 0
                    then Name(s)
                    else Jobs(js)
                in either(i + 1)(n)(w)
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> either(i + 1)(n)

let recursive walk k acc =
    if k == 0
    then acc
    else walk(k - 1)(renamed(0)(k)(Name("abc")) :: split(0)(k)(Name("abc")) :: either(0)(k)(Name("abc")) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let first = walk(7)([])

let second = walk(5)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(first) + "/ " + joined(second))
