// expect: n7:a7,b7|n1:a1,b1 last=n4:a4,b4
// A loop pushes a helper's owned record result (a string and a list of strings, both parts of a
// fresh counted record released right after the helper returns) onto a stack it keeps in the
// arena because a closure captures a popped head; some pushes are never popped. The arena cells
// hold copies of the results and the owned results are released at each push. The stack and the
// closure are returned and read after 1,000 further allocations. An unused helper returning a
// closure declines the closure gate for the program.
type Source =
    | label: Str
    | tags: List(Str)

type Fact =
    | name: Str
    | tags: List(Str)

let thunk f x =
    given (_u) -> f(x)

let source (step: Int) = Source(label = "n" + Ashes.Text.fromInt(step), tags = ["a" + Ashes.Text.fromInt(step), "b" + Ashes.Text.fromInt(step)])

let factOf (s: Source) = Fact(name = s.label, tags = s.tags)

let render (f: Fact) = f.name + ":" + Ashes.Text.join(",")(f.tags)

let recursive fold (step: Int) (facts: List(Fact)) (last: Int -> Str) =
    if step >= 10
    then (facts, last)
    else
        match step % 3 with
            | 1 ->
                fold(step + 1)(factOf(source(step)) :: facts)(last)
            | 2 ->
                match step % 2 with
                    | 0 -> fold(step + 1)(facts)(last)
                    | _ ->
                        match facts with
                            | [] -> fold(step + 1)(facts)(last)
                            | first :: rest ->
                                let show =
                                    given (_) -> render(first)
                                in fold(step + 1)(rest)(show)
            | _ -> fold(step + 1)(facts)(last)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength("x" + Ashes.Text.fromInt(n)))

let recursive renderAll (facts: List(Fact)) =
    match facts with
        | [] -> ""
        | one :: [] -> render(one)
        | one :: more -> render(one) + "|" + renderAll(more)

match fold(0)([])(given (_) -> "none") with
    | (facts, last) ->
        match churn(1000)(0) > 0 with
            | true -> Ashes.IO.print(renderAll(facts) + " last=" + last(0))
            | false -> Ashes.IO.print("bad")
