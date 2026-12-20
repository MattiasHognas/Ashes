// expect-compile-error: ASH036
trait Label(a) =
    | text : a -> Str

let render : a -> b -> Str requires {Label(a)} =
    given (value) ->
        given (other) -> Label.text(value)

let apply (callback: Int -> Int -> Str) = callback(1)(2)

render
|> apply
|> Ashes.IO.print
