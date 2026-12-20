// expect: 3 15 60
// A local let or a pattern binder named like a top-level function that needs a capability is another
// function: its call takes no provider dictionaries (main rejected the program with ASH036).
capability Ord(a) =
    | compare : a -> a -> Int

provide Ord(Int) =
    | compare =
        given (a) ->
            given (b) -> a - b

let smaller : a -> a -> a needs {Ord(a)} =
    given (x) ->
        given (y) ->
            if Ord.compare(x)(y) < 0
            then x
            else y

let thunk f x =
    given (_u) -> f(x)

let viaLocal n =
    (let smaller =
        given (a) ->
            given (b) -> a + b
    in smaller(n)(10))

let viaPattern n =
    match (n, given (a) ->
        given (b) -> a * b) with
        | (_, smaller) -> smaller(n)(10)

Ashes.IO.print(Ashes.Text.fromInt(smaller(3)(4)) + " " + Ashes.Text.fromInt(viaLocal(5)) + " " + Ashes.Text.fromInt(viaPattern(6)))
