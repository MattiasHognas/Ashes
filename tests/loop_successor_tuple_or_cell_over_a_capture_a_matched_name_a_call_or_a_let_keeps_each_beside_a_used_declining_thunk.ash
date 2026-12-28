// expect: used! 45 45 5 5 4 45 45 4 5 4 45 45 5 5 4 45 45 4 5 4 / 13 33 11 13 33 5 5 3 43 33 10 43 33 4 5 3 43 33 13 43 33 1 5 3 13 33 12 13 33 5 5 3 43 33 11 43 33 4 5 3 / 23 23 3 3 2 23 23 2 3 2 23 23 3 3 2 
// Loops hand on a tuple bound by a let, a tuple written in the call or a constructor cell written
// in the call, each over captured values, names matched out of the parameter, another
// function's cell, and values bound by a let. A two-field cell written in the call over a captured
// text and list took no reference to them, and the copy the counted parameter takes released
// both on every turn (a crash). Results are kept in lists and read at the end.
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

let size pair =
    match pair with
        | (s, js) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let keepPair pair =
    match pair with
        | (_s, js) -> ("kept", js)

let keep last =
    match last with
        | Jobs(js) -> Two("kept")(js)
        | Two(_s, js) -> Jobs(js)
        | _ ->
            []
            |> churn(5)
            |> Jobs

let tupleOverCaptures label keepme n =
    (let recursive go i last =
        if i == n
        then size(last)
        else
            let w = (label, keepme)
            in go(i + 1)(w)
    in go(0)(("a", [])))

let recursive tupleFromCall i n last =
    if i == n
    then size(last)
    else
        if i % 3 == 0
        then tupleFromCall(i + 1)(n)((Ashes.Text.fromInt(i), churn(3)([])))
        else
            let w = keepPair(last)
            in tupleFromCall(i + 1)(n)(w)

let recursive tupleOverLets i n last =
    if i == n
    then size(last)
    else
        let names = churn(3)([])
        in
            let text = Ashes.Text.fromInt(i + 100)
            in
                let w = (text, names)
                in tupleOverLets(i + 1)(n)(w)

let tupleInCallOverCaptures label keepme n =
    (let recursive go i last =
        if i == n
        then size(last)
        else go(i + 1)((label, keepme))
    in go(0)(("a", [])))

let recursive tupleInCallOverMatched i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) -> tupleInCallOverMatched(i + 1)(n)((h, t))
            | (s, _) -> tupleInCallOverMatched(i + 1)(n)((s, churn(3)([])))

let recursive tupleInCallFromCall i n last =
    if i == n
    then size(last)
    else
        if i % 3 == 0
        then tupleInCallFromCall(i + 1)(n)((Ashes.Text.fromInt(i), churn(3)([])))
        else
            last
            |> keepPair
            |> tupleInCallFromCall(i + 1)(n)

let recursive tupleInCallOverLets i n last =
    if i == n
    then size(last)
    else
        let names = churn(3)([])
        in
            let text = Ashes.Text.fromInt(i + 100)
            in tupleInCallOverLets(i + 1)(n)((text, names))

let cellOverCaptures label keepme n =
    (let recursive go i last =
        if i == n
        then weight(last)
        else
            if i % 2 == 0
            then
                keepme
                |> Two(label)
                |> go(i + 1)
            else go(i + 1)(Name(label))
    in go(0)(Name("a")))

let recursive cellOverMatched i n last =
    if i == n
    then weight(last)
    else
        match last with
            | Jobs(h :: t) ->
                t
                |> Two(h)
                |> cellOverMatched(i + 1)(n)
            | Two(s, js) ->
                if i % 2 == 0
                then cellOverMatched(i + 1)(n)(Name(s))
                else cellOverMatched(i + 1)(n)(Jobs(js))
            | _ ->
                []
                |> churn(5)
                |> Jobs
                |> cellOverMatched(i + 1)(n)

let recursive cellFromCall i n last =
    if i == n
    then weight(last)
    else
        last
        |> keep
        |> cellFromCall(i + 1)(n)

let recursive cellOverLets i n last =
    if i == n
    then weight(last)
    else
        let names = churn(3)([])
        in
            let text = Ashes.Text.fromInt(i + 100)
            in
                if i % 2 == 0
                then
                    names
                    |> Two(text)
                    |> cellOverLets(i + 1)(n)
                else cellOverLets(i + 1)(n)(Name(text))

let recursive walk label mine k acc =
    if k == 0
    then acc
    else walk(label)(mine)(k - 1)(tupleOverCaptures(label)(mine)(k) :: tupleInCallOverCaptures(label)(mine)(k) :: cellOverCaptures(label)(mine)(k) :: Ashes.Collection.List.length(mine) :: Ashes.Text.byteLength(label) :: acc)

let recursive others k acc =
    if k == 0
    then acc
    else others(k - 1)(tupleFromCall(0)(k)((Ashes.Text.fromInt(12), churn(2)([]))) :: tupleOverLets(0)(k)(("a", [])) :: tupleInCallOverMatched(0)(k)((Ashes.Text.fromInt(12), churn(2)([]))) :: tupleInCallFromCall(0)(k)(("a", [])) :: tupleInCallOverLets(0)(k)(("a", [])) :: cellOverMatched(0)(k)(Name("abc")) :: cellFromCall(0)(k)(Name("abc")) :: cellOverLets(0)(k)(Name("abc")) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let first =
    walk(Ashes.Text.fromInt(1000))(churn(5)([]))(4)([])

let second = others(5)([])

let third =
    walk(Ashes.Text.fromInt(77))(churn(3)([]))(3)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(first) + "/ " + joined(second) + "/ " + joined(third))
