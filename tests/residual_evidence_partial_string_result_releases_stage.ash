// expect: 7 true|8 true
trait Describe(a) =
    | describe : a -> Str

implement Describe(Int) =
    | describe =
        given (value) -> Ashes.Text.fromInt(value)

let render first =
    (let prefix = Describe.describe(first)
    in
        given (last) -> prefix + " " + Ashes.Trait.Show.show(last))

let use first =
    (let partial = render(first)
    in partial(true))

Ashes.IO.print(use(7) + "|" + use(8))
