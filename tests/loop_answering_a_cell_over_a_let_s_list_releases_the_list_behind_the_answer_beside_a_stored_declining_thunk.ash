// expect: used! 0 1 6 0 1 1 2 3 3 3 1 2 6 1 2 2 3 3 3 2 3 6 2 3 3 4 3 3 3 3 4 6 3 4 4 5 3 3 4 5 6 4 5 5 1 3 5 6 6 5 6 6 2 3 3 3 3 6 6 6 5 6 6 3 3 3 3 6 6 6 5 6 6 4 3 3 6 6 6 6 6 6 5 3 3 3 2000 0 1 6 0 1 1 2 3 3 3 1 2 6 1 2 2 3 3 3 2 3 6 2 3 3 4 3 3 3 3 4 6 3 4 4 5 3 3 4 5 6 4 5 5 1 3 5 6 6 5 6 6 2 3 3 3 3 6 6 6 5 6 6 3 3 3 3 6 6 6 5 6 6 4 3 3 6 6 6 6 6 6 5 3 3 3 
// A loop answers a cell its let built over a list another let holds: by its name, a second name,
// matched out of a pair, from an exit inside another, and put onto the accumulator. The list was
// kept alive for the answer and its owner forgotten. It is released behind the copy the return
// makes. The answers are kept in a list and read twice, with other work between.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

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

let recursive plain i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                if i == 6
                then z
                else plain(i + 1)(n)(z)

let recursive renamed i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                let y = z
                in
                    if i == 6
                    then y
                    else renamed(i + 1)(n)(best)

let recursive oneTurn i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                let y = z
                in
                    if i == 6
                    then y
                    else best

let recursive nested i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                let y = z
                in
                    if i == 6
                    then
                        if n == 9
                        then y
                        else best
                    else nested(i + 1)(n)(y)

let recursive matched i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                match best with
                    | Two(_, _) ->
                        if i > 5
                        then z
                        else matched(i + 1)(n)(best)
                    | _ ->
                        if i == 7
                        then best
                        else matched(i + 1)(n)(best)

let recursive paired i n best =
    if i == n
    then best
    else
        let names = churn(i)([])
        in
            let z = Two("k")(names)
            in
                match (z, i) with
                    | (y, _) ->
                        if i == 6
                        then y
                        else paired(i + 1)(n)(best)

let recursive consed i n acc =
    if i == n
    then acc
    else
        let names = churn(3)([])
        in
            let z = Jobs(names)
            in
                match acc with
                    | x :: _ ->
                        if weight(x) == i
                        then z :: acc
                        else
                            if i > 5
                            then acc
                            else consed(i + 1)(n)(z :: acc)
                    | _ -> consed(i + 1)(n)([z])

let recursive exits i n =
    (let names = churn(i)([])
    in
        let z = Two("k")(names)
        in
            if i == 6
            then z
            else
                if i > n
                then Jobs(names)
                else exits(i + 1)(n))

let recursive rounds k acc =
    if k == 0
    then acc
    else
        let start =
            []
            |> churn(k)
            |> Two("ab")
        in
            rounds(k - 1)(plain(0)(k)(start) :: renamed(0)(k)(start) :: oneTurn(6)(k)(start) :: nested(0)(k)(start) :: matched(0)(k)(start) :: paired(0)(k)(start) :: exits(0)(k % 5) :: Ashes.Collection.List.append(consed(k % 6)(9)([]))(acc))

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest ->
            Ashes.Text.fromInt(weight(x)) + " " + joined(rest)

let answers = rounds(9)([])

let noise = churn(2000)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + joined(answers))
