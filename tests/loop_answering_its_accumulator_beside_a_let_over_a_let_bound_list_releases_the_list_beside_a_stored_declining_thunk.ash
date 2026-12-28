// expect: used! 15 bcdefghijklmnopqrstuvwxyz3bcdefghijklmnopqrstuvwxyz5 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz3 bcdefghijklmnopqrstuvwxyz2 bcdefghijklmnopqrstuvwxyz1 12 bcdefghijklmnopqrstuvwxyz3bcdefghijklmnopqrstuvwxyz5 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz3 bcdefghijklmnopqrstuvwxyz2 9 bcdefghijklmnopqrstuvwxyz3bcdefghijklmnopqrstuvwxyz5 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz3 6 qbcdefghijklmnopqrstuvwxyz5 bcdefghijklmnopqrstuvwxyz4 bcdefghijklmnopqrstuvwxyz4 3 qbcdefghijklmnopqrstuvwxyz5 none 0 qbcdefghijklmnopqrstuvwxyz6 bcdefghijklmnopqrstuvwxyz6 0 qbcdefghijklmnopqrstuvwxyz7 none 500
// A loop binds a cell over a list its own let holds and answers its accumulator, which holds
// neither. The cell was taken for a call's result that may view the list, so the list was kept
// alive for the answer and released by no one. The other loops answer a real view of a let's
// text, through a match, a second name and a let of the matched part, which has to outlive it.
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

let recursive loopM i n acc =
    if i == n
    then acc
    else
        let names = churn(3)([])
        in
            let z = Jobs(names)
            in
                if i > 5
                then acc
                else loopM(i + 1)(n)(z :: acc)

let recursive scan i n text acc =
    if i == n
    then acc
    else
        let line = text + Ashes.Text.fromInt(i)
        in
            let parts = Ashes.Text.unconsText(line)
            in
                match parts with
                    | None -> acc
                    | Some((_, rest)) ->
                        if i > 4
                        then acc + rest
                        else
                            if i == 3
                            then scan(i + 1)(n)(text)(rest)
                            else scan(i + 1)(n)(text)(acc)

let recursive hold i n text acc =
    if i == n
    then acc
    else
        let line = text + Ashes.Text.fromInt(i)
        in
            let parts = Ashes.Text.unconsText(line)
            in
                if i > 4
                then acc
                else
                    match parts with
                        | None -> acc
                        | Some((_, rest)) -> hold(i + 1)(n)(text)(rest :: acc)

let recursive derived i n text acc =
    if i == n
    then acc
    else
        let line = text + Ashes.Text.fromInt(i)
        in
            let parts = Ashes.Text.unconsText(line)
            in
                let copy = parts
                in
                    let tail =
                        match copy with
                            | None -> ""
                            | Some((_, rest)) -> rest
                    in
                        if i > 3
                        then
                            if i % 2 == 0
                            then tail
                            else acc
                        else derived(i + 1)(n)(text)(acc)

let recursive rounds k acc =
    if k == 0
    then acc
    else
        rounds(k - 1)(Ashes.Text.fromInt(total(loopM(k)(9)([]))(0)) :: scan(k)(9)("abcdefghijklmnopqrstuvwxyz")("q") :: derived(k)(9)("abcdefghijklmnopqrstuvwxyz")("none") :: Ashes.Collection.List.append(hold(k)(9)("abcdefghijklmnopqrstuvwxyz")([]))(acc))

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + " " + joined(rest)

let answers = rounds(7)([])

let noise = churn(500)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
