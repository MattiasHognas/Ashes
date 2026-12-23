// expect: used! 5 5 5 4 5 4 5 4 5 5 5 4 5 4 5 4 / 3 3 3 2 3 2 3 2 3 3 3 2 
// An inner loop hands on a let-bound cell over a list or a text it captured from the function
// around it: the cell took no reference to the capture. The copy the counted parameter takes of
// the named cell released the captured value on every turn, and the next turn read a freed list
// (a crash). The captured values are measured again after each loop.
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

let run keepme n =
    (let recursive go i last =
        if i == n
        then weight(last)
        else
            let w = Jobs(keepme)
            in go(i + 1)(w)
    in go(0)(Name("a")))

let runBoth keepme label n =
    (let recursive go i last =
        if i == n
        then weight(last)
        else
            let w =
                if i % 2 == 0
                then Two(label)(keepme)
                else Name(label)
            in
                let v = w
                in go(i + 1)(v)
    in go(0)(Name("a")))

let recursive walk mine label k acc =
    if k == 0
    then acc
    else walk(mine)(label)(k - 1)(run(mine)(k) :: runBoth(mine)(label)(k) :: Ashes.Collection.List.length(mine) :: Ashes.Text.byteLength(label) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let first =
    walk(churn(5)([]))(Ashes.Text.fromInt(1000))(4)([])

let second =
    walk(churn(3)([]))(Ashes.Text.fromInt(77))(3)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(first) + "/ " + joined(second))
