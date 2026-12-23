// expect: used! start6/6 renamed/2 start6/6 start6/6 chosen start6/6 start7/7 renamed/2 paired start7/7 chosen plain start8/8 renamed/2 start8/8 start8/8 chosen plain nested/2 renamed/2 paired start9/9 chosen plain 2000 start6/6 renamed/2 start6/6 start6/6 chosen start6/6 start7/7 renamed/2 paired start7/7 chosen plain start8/8 renamed/2 start8/8 start8/8 chosen plain nested/2 renamed/2 paired start9/9 chosen plain 
// A loop chooses between a cell its let bound and its parameter in an exit inside another: in a
// nested if, in a match on the parameter, with the cell renamed twice or matched out of a pair.
// The inner choice was taken for the parameter, a counted value, so the scopes around it gave
// their arena back under the cell the loop then answered (a crash). The answers are kept in a
// list and read twice, with other work between.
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

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let mk v =
    []
    |> churn(3)
    |> Two("s")

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> "jobs"
        | Two(s, js) ->
            s + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(js))
        | Fn(f) ->
            0
            |> f
            |> Ashes.Text.fromInt

let recursive nested i n best =
    if i == n
    then best
    else
        let z = Two("nested")(["a", "b"])
        in
            if i == 6
            then
                if n == 9
                then z
                else best
            else nested(i + 1)(n)(best)

let recursive renamed i n best =
    if i == n
    then best
    else
        let z = Two("renamed")(["a", "b"])
        in
            let y = z
            in
                let x = y
                in
                    if i == 6
                    then
                        if n == 9
                        then x
                        else best
                    else renamed(i + 1)(n)(x)

let recursive paired i n best =
    if i == n
    then best
    else
        let z = Name("paired")
        in
            match (z, i) with
                | (y, _) ->
                    if i == 6
                    then
                        if n == 8
                        then best
                        else y
                    else paired(i + 1)(n)(best)

let recursive chosen i n best =
    if i == n
    then best
    else
        let z = Name("chosen")
        in
            if i > 3
            then
                match best with
                    | Two(_, _) -> best
                    | _ -> z
            else chosen(i + 1)(n)(best)

let recursive plain i n best =
    if i == n
    then best
    else
        let z = Name("plain")
        in
            if i == 6
            then z
            else plain(i + 1)(n)(best)

let recursive rounds k acc =
    if k == 5
    then acc
    else
        let start =
            []
            |> churn(k)
            |> Two("start" + Ashes.Text.fromInt(k))
        in rounds(k - 1)(nested(0)(k)(start) :: renamed(0)(k)(start) :: paired(0)(k)(start) :: chosen(0)(k)(start) :: chosen(0)(k)(Name("other")) :: plain(0)(k)(start) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> show(x) + " " + joined(rest)

let answers = rounds(9)([])

let noise = churn(2000)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + joined(answers))
