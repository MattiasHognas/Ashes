// expect: used! jobs0 0 3 jobs1 jobs1 1 4 jobs1 jobs1 3 7 jobs1 jobs3 6 8 jobs1 jobs4 10 11 jobs1 jobs4 15 12 jobs1 2000 jobs0 0 3 jobs1 jobs1 1 4 jobs1 jobs1 3 7 jobs1 jobs3 6 8 jobs1 jobs4 10 11 jobs1 jobs4 15 12 jobs1 
// A helper answers a cell over a list its own let holds, and is written into a loop, or the loop
// binds such a cell itself: read and dropped, bound first, put onto the accumulator, or handed on
// on some turns. The list was kept alive for the answer and forgotten, one list for every turn.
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

let build k =
    (let names = churn(k)([])
    in
        let z = Two("k")(names)
        in
            if k > 3
            then z
            else
                let y = z
                in y)

let recursive read i n sum =
    if i == n
    then sum
    else
        read(i + 1)(n)(sum + weight(build(i)))

let recursive bound i n sum =
    if i == n
    then sum
    else
        let r =
            let names = churn(3)([])
            in
                let z = Two("k")(names)
                in
                    if i % 2 == 0
                    then z
                    else Name("x")
        in bound(i + 1)(n)(sum + weight(r))

let recursive gathered i acc =
    if i == 0
    then acc
    else
        gathered(i - 1)((let names = churn(i)([])
        in
            let z = Jobs(names)
            in z) :: acc)

let recursive latest i n last =
    if i == n
    then last
    else
        let r =
            let names = churn(i)([])
            in
                let z = Jobs(names)
                in z
        in
            if i % 3 == 2
            then latest(i + 1)(n)(last)
            else latest(i + 1)(n)(r)

let recursive rounds k acc =
    if k == 0
    then acc
    else
        rounds(k - 1)(latest(0)(k)(Name("start")) :: Name(0
        |> read(0)(k)
        |> Ashes.Text.fromInt) :: Name(0
        |> bound(0)(k)
        |> Ashes.Text.fromInt) :: Jobs([0
        |> total(gathered(k)([]))
        |> Ashes.Text.fromInt]) :: acc)

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) ->
            "jobs" + Ashes.Text.fromInt(Ashes.Collection.List.length(js))
        | Two(s, js) -> s
        | Fn(f) -> "fn"

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> show(x) + " " + joined(rest)

let answers = rounds(6)([])

let noise = churn(2000)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + joined(answers))
