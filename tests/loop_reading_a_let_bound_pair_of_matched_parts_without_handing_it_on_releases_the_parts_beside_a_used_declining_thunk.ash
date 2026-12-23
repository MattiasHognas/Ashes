// expect: used! 41 27 1 31 3 15 15 1 2 15 41 15 41 28 1 63 3 15 30 1 2 15 82 15 56 29 1 96 3 30 45 1 3 15 123 15 56 30 1 130 3 30 60 1 2 15 164 15 71 31 1 165 3 45 75 1 3 15 205 15 26
// A loop binds a pair over a text and a list matched out of its parameter only to read it: on
// one branch, in a closure, matched again, or beside a self call that hands on something else.
// The pair took references that only a pair handed on gave back. Its two parts are judged apart,
// since the list is only borrowed while the loop keeps its parameter. The pair is also kept by an
// accumulator, by closures in a list, and as the best one so far, where it has to stay.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let size pair =
    match pair with
        | (s, js) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let recursive oneBranch i n last sum =
    if i == n
    then sum + size(last)
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        if i % 2 == 0
                        then size(w)
                        else 0
                | _ -> 3
        in oneBranch(i + 1)(n)(last)(sum + r)

let recursive matchedAgain i n last sum =
    if i == n
    then sum + size(last)
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        match w with
                            | (a, b) -> Ashes.Text.byteLength(a)
                | _ -> 3
        in matchedAgain(i + 1)(n)(last)(sum + r)

let recursive answersText i n last sum =
    if i == n
    then sum
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        match w with
                            | (a, _) -> a
                | _ -> "none"
        in answersText(i + 1)(n)(last)(r)

let recursive inClosure i n last sum =
    if i == n
    then sum
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        let f =
                            given (x) -> size(w) + x
                        in f(i) + f(1)
                | _ -> 3
        in inClosure(i + 1)(n)(last)(sum + r)

let recursive textOf i n last sum =
    if i == n
    then sum
    else
        let r =
            match last with
                | (_s, h :: t) ->
                    let w = (h, t)
                    in
                        Ashes.Text.fromInt(size(w)) + h
                | _ -> "none"
        in textOf(i + 1)(n)(last)(r)

let recursive keptByTurns i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if size(w) > 100
                    then acc
                    else
                        if i % 2 == 0
                        then keptByTurns(i + 1)(n)(last)(w :: acc)
                        else keptByTurns(i + 1)(n)(last)(acc)
            | _ -> acc

let recursive onlyRead i n last sum =
    if i == n
    then sum
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if size(w) > 100
                    then size(w)
                    else onlyRead(i + 1)(n)(last)(sum + size(w))
            | _ -> sum

let recursive firstPart i n last txt =
    if i == n
    then txt
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match w with
                        | (a, _) -> firstPart(i + 1)(n)(last)(a)
            | _ -> txt

let recursive texts i n last txt =
    if i == n
    then txt
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if i % 2 == 0
                    then texts(i + 1)(n)(last)(txt + h)
                    else
                        w
                        |> size
                        |> Ashes.Text.fromInt
                        |> texts(i + 1)(n)(last)
            | _ -> txt

let recursive handedToAnother i n last best =
    if i == n
    then best
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in handedToAnother(i + 1)(n)(last)(w)
            | _ -> best

let recursive closures i n last acc =
    if i == n
    then acc
    else
        match last with
            | (_s, h :: t) ->
                let w = (h + "z", t)
                in
                    let v = (h, t)
                    in
                        if size(w) > 1000
                        then acc
                        else
                            closures(i + 1)(n)(last)((given (x) -> size(w) + size(v) + x) :: acc)
            | _ -> acc

let recursive largest i n last best =
    if i == n
    then best
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if size(w) > size(best)
                    then largest(i + 1)(n)(last)(w)
                    else
                        if i == 7
                        then w
                        else largest(i + 1)(n)((h, t))(best)
            | _ -> best

let recursive sizes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sizes(rest)(acc + size(x))

let recursive calls xs acc =
    match xs with
        | [] -> acc
        | f :: rest -> calls(rest)(acc + f(1))

let recursive rounds k start acc =
    if k == 0
    then acc
    else
        rounds(k - 1)(start)(oneBranch(0)(k)(start)(0) :: matchedAgain(0)(k)(start)(0) :: Ashes.Text.byteLength(answersText(0)(k)(start)("q")) :: inClosure(0)(k)(start)(0) :: Ashes.Text.byteLength(textOf(0)(k)(start)("q")) :: sizes(keptByTurns(0)(k)(start)([]))(0) :: onlyRead(0)(k)(start)(0) :: Ashes.Text.byteLength(firstPart(0)(k)(start)("q")) :: Ashes.Text.byteLength(texts(0)(k)(start)("q")) :: size(handedToAnother(0)(k)(start)(("", []))) :: calls(closures(0)(k)(start)([]))(0) :: size(largest(0)(k)(start)(("", []))) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let start = (Ashes.Text.fromInt(12), churn(6)([]))

let answers = rounds(5)(start)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(size(start)))
