// expect: 1 1 1 1 1 1 1 1 0 0t | 3 8 5 5 4 3 3 2 5 1t | 10 15 14 20 24 13 9 4 5 3q2 | 1048 1099 1174 1439 1664 1165 852 1024 5 292text36
// A loop hands on a closure over a part of the list, pair or record it replaces on the same back
// edge, and calls it in the next rounds. The closure captures a function that captures functions of
// its own, so no copy of it can own the part. The head, the second element, the rest, the whole
// value, a pair's part and a record's; the closure written in place or chosen by an if; with one back
// edge or a second one handing the closure on; an Int and a Str result, and the closure itself as the
// loop's result. 0, 1, 2 and 40 rounds.
let size s =
    ","
    |> Ashes.Text.split(s)
    |> Ashes.Text.join("")
    |> Ashes.Text.byteLength

let tx i = "text" + Ashes.Text.fromInt(i)

let recursive fill n (acc: List(Str)) =
    if n == 0
    then acc
    else fill(n - 1)(tx(n) :: acc)

let churn n =
    Ashes.Collection.List.length(fill(n)([])) - n

let next i = [tx(i), tx(i * i), "x"]

type State =
    | name: Str
    | rest: List(Str)

let recursive head i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | f :: _ ->
                head(i - 1)(sum + k(i) + churn(50))(next(i))(given (j: Int) -> j + size(f))
            | [] -> head(i - 1)(sum)(["b"])(k)

let recursive second i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | _ :: f :: _ ->
                second(i - 1)(sum + k(i) + churn(50))(next(i))(given (j: Int) -> j + size(f))
            | _ ->
                second(i - 1)(sum)(next(i))(k)

let recursive rest i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | _ :: r ->
                rest(i - 1)(sum + k(i) + churn(50))(next(i))(given (j: Int) ->
                    j + size(Ashes.Text.join("-")(r)))
            | [] ->
                rest(i - 1)(sum)(next(i))(k)

let recursive whole i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        whole(i - 1)(sum + k(i) + churn(50))(next(i))(given (j: Int) ->
            j + size(Ashes.Text.join("-")(st)))

let recursive pair i sum (st: (Str, List(Str))) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | (f, r) ->
                pair(i - 1)(sum + k(i) + churn(50))((tx(i), next(i)))(given (j: Int) ->
                    j + size(f) + size(Ashes.Text.join("-")(r)))

let recursive record i sum (st: State) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | State { name = f, rest = r } ->
                record(i - 1)(sum + k(i) + churn(50))(State(name = tx(i), rest = next(i)))(given (j: Int) -> j + size(f) + Ashes.Collection.List.length(r))

let recursive chosen i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | f :: r ->
                chosen(i - 1)(sum + k(i) + churn(50))(next(i))(if i % 3 == 0
                then k
                else
                    if i % 3 == 1
                    then
                        given (j: Int) -> j + size(f)
                    else
                        given (j: Int) ->
                            j - size(Ashes.Text.join("-")(r)))
            | [] -> chosen(i - 1)(sum)(["b"])(k)

let recursive two i sum (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then sum + k(1)
    else
        match st with
            | f :: _ ->
                if i % 7 == 0
                then
                    two(i - 1)(sum + k(i) + churn(50))(next(i))(given (j: Int) -> j + size(f))
                else
                    two(i - 1)(sum + k(i) + churn(50))(next(i))(k)
            | [] -> two(i - 1)(sum)(["b"])(k)

let recursive text i sum (st: List(Str)) (k: Int -> Str) =
    if i == 0
    then Ashes.Text.fromInt(sum) + k(1)
    else
        match st with
            | f :: _ ->
                if i % 2 == 0
                then
                    text(i - 1)(sum + Ashes.Text.byteLength(k(i)) + churn(50))(next(i))(given (j: Int) -> f + Ashes.Text.fromInt(j + size(f)))
                else
                    text(i - 1)(sum + Ashes.Text.byteLength(k(i)) + churn(50))(next(i))(k)
            | [] -> text(i - 1)(sum)(["b"])(k)

let recursive last i (st: List(Str)) (k: Int -> Int) =
    if i == 0
    then k
    else
        match st with
            | f :: _ ->
                last(i - 1)(next(i + k(0)))(given (j: Int) -> j + size(f))
            | [] -> last(i - 1)(["b"])(k)

let id (j: Int) = j

let digits (j: Int) = Ashes.Text.fromInt(j)

let line n =
    (let k = last(n)(["start"])(id)
    in
        let numbers =
            [head(n)(0)(["q"])(id), second(n)(0)(["q", "second"])(id), rest(n)(0)(["q", "r", "s"])(id), whole(n)(0)(["q", "w"])(id), pair(n)(0)(("p", ["q"]))(id), record(n)(0)(State(name = "n", rest = []))(id), chosen(n)(0)(["q"])(id), two(n)(0)(["q"])(id), 1000
            |> churn
            |> k]
        in
            Ashes.Text.join(" ")(Ashes.Collection.List.map(digits)(numbers)) + " " + text(n)(0)(["q"])(given (j: Int) -> "t"))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(40))
